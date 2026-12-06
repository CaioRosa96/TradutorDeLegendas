import hashlib
import os
import sqlite3
import threading
from collections.abc import Iterable, Mapping, Sequence
from contextlib import closing
from typing import Final

from .config import GerenciadorConfig

SCHEMA_VERSION: Final[int] = 1
_COLUNAS_ESQUEMA_V1: Final[tuple[tuple[str, str], ...]] = (
    ("src_lang", "TEXT"),
    ("dest_lang", "TEXT"),
    ("texto_traduzido", "TEXT"),
    ("data_criacao", "TIMESTAMP"),
)


class CacheTraducoes:
    """
    Sistema de Caching em Banco de Dados (SQLite) para traduções.
    Previne que o mesmo bloco exato de texto seja enviado ao Google duas vezes,
    economizando tempo e protegendo contra rate-limits.
    Funciona como Checkpoint: se uma tradução grande cair aos 90%,
    a próxima tentativa vai pular os primeiros 90% instantaneamente.
    """
    SCHEMA_VERSION = SCHEMA_VERSION
    TIMEOUT_SEGUNDOS = 30.0
    CHUNK_PARAMETROS = 500

    def __init__(self, db_path: str | None = None):
        self._lock = threading.RLock()
        caminho = db_path or os.environ.get("TRADUTOR_CACHE_DB") or "cache_traducoes.db"
        if os.path.isabs(caminho):
            self.db_path = caminho
        else:
            self.db_path = os.path.join(GerenciadorConfig.DIRETORIO_EXECUCAO, caminho)
        self._init_db()

    def _get_connection(self) -> sqlite3.Connection:
        """Retorna uma conexão SQLite configurada com timeout estendido para alta concorrência."""
        conn = sqlite3.connect(self.db_path, timeout=self.TIMEOUT_SEGUNDOS, check_same_thread=False)
        conn.execute("PRAGMA busy_timeout=30000;")
        conn.execute("PRAGMA synchronous=NORMAL;")
        return conn

    def _init_db(self) -> None:
        """Cria a tabela de cache, aplica migrações via PRAGMA user_version e ativa o modo WAL."""
        pasta_pai = os.path.dirname(os.path.abspath(self.db_path))
        if pasta_pai:
            os.makedirs(pasta_pai, exist_ok=True)
        with self._lock, closing(self._get_connection()) as conn, conn:
            conn.execute("PRAGMA journal_mode=WAL;")
            conn.execute("PRAGMA synchronous=NORMAL;")
            versao_atual = int(conn.execute("PRAGMA user_version;").fetchone()[0])
            conn.execute(
                """
                CREATE TABLE IF NOT EXISTS traducoes (
                    hash_origem TEXT PRIMARY KEY,
                    src_lang TEXT,
                    dest_lang TEXT,
                    texto_traduzido TEXT,
                    data_criacao TIMESTAMP DEFAULT CURRENT_TIMESTAMP
                )
                """
            )
            if versao_atual < self.SCHEMA_VERSION:
                self._migrar_schema_legado(conn)
                conn.execute(f"PRAGMA user_version = {int(self.SCHEMA_VERSION)};")

    @staticmethod
    def _migrar_schema_legado(conn: sqlite3.Connection) -> None:
        """Garante que bancos legados (user_version=0) possuam todas as colunas do esquema v1."""
        existentes = {row[1] for row in conn.execute("PRAGMA table_info(traducoes);").fetchall()}
        for nome_coluna, tipo_coluna in _COLUNAS_ESQUEMA_V1:
            if nome_coluna not in existentes:
                conn.execute(f"ALTER TABLE traducoes ADD COLUMN {nome_coluna} {tipo_coluna};")

    def obter_versao_schema(self) -> int:
        """Retorna o número formal do esquema gravado em PRAGMA user_version."""
        with closing(self._get_connection()) as conn:
            row = conn.execute("PRAGMA user_version;").fetchone()
            return int(row[0]) if row else 0

    def _gerar_hash(
        self,
        texto: str,
        src_lang: str,
        dest_lang: str,
        provedor: str = "google",
    ) -> str:
        """Gera assinatura SHA-256 preservando compatibilidade legada para o provedor Google."""
        if not provedor or provedor == "google":
            raw = f"{src_lang}_{dest_lang}_{texto}"
        else:
            raw = f"{provedor}_{src_lang}_{dest_lang}_{texto}"
        return hashlib.sha256(raw.encode('utf-8')).hexdigest()

    def get(
        self,
        texto: str,
        src_lang: str,
        dest_lang: str,
        provedor: str = "google",
    ) -> str | None:
        """Busca uma tradução no cache. Retorna None se não existir."""
        h = self._gerar_hash(texto, src_lang, dest_lang, provedor=provedor)
        with closing(self._get_connection()) as conn:
            cursor = conn.execute("SELECT texto_traduzido FROM traducoes WHERE hash_origem=?", (h,))
            row = cursor.fetchone()
            if row:
                return row[0]
        return None

    def put(
        self,
        texto: str,
        src_lang: str,
        dest_lang: str,
        texto_traduzido: str,
        provedor: str = "google",
    ) -> None:
        """Salva uma nova tradução no cache."""
        if texto_traduzido is None:
            return
        h = self._gerar_hash(texto, src_lang, dest_lang, provedor=provedor)
        with self._lock, closing(self._get_connection()) as conn, conn:
            conn.execute('''
                INSERT OR REPLACE INTO traducoes
                (hash_origem, src_lang, dest_lang, texto_traduzido)
                VALUES (?, ?, ?, ?)
            ''', (h, src_lang, dest_lang, texto_traduzido))

    def get_many(
        self,
        textos: Sequence[str],
        src_lang: str,
        dest_lang: str,
        provedor: str = "google",
    ) -> dict[str, str]:
        """Busca traduções em lote para múltiplos textos com os mesmos idiomas e provedor.

        Fatia a busca em chunks de até 500 parâmetros para respeitar SQLITE_MAX_VARIABLE_NUMBER.
        Retorna dicionário {texto_original: texto_traduzido}.
        """
        if not textos:
            return {}

        hash_para_texto: dict[str, str] = {}
        for t in textos:
            h = self._gerar_hash(t, src_lang, dest_lang, provedor=provedor)
            hash_para_texto[h] = t

        hashes = list(hash_para_texto.keys())
        resultados: dict[str, str] = {}

        with closing(self._get_connection()) as conn:
            for i in range(0, len(hashes), self.CHUNK_PARAMETROS):
                chunk = hashes[i : i + self.CHUNK_PARAMETROS]
                placeholders = ",".join("?" for _ in chunk)
                query = f"SELECT hash_origem, texto_traduzido FROM traducoes WHERE hash_origem IN ({placeholders})"
                cursor = conn.execute(query, chunk)
                for h_origem, trad in cursor.fetchall():
                    if h_origem in hash_para_texto:
                        resultados[hash_para_texto[h_origem]] = trad

        return resultados

    def buscar_lote(
        self,
        textos: Sequence[str],
        src_lang: str = "auto",
        dest_lang: str = "pt",
        provedor: str = "google",
    ) -> dict[str, str]:
        """Fachada de busca em lote."""
        return self.get_many(textos, src_lang, dest_lang, provedor=provedor)

    def put_many(
        self,
        itens: Mapping[str, str] | Sequence[tuple[str, str, str, str]],
        src_lang: str = "auto",
        dest_lang: str = "pt",
        provedor: str = "google",
    ) -> None:
        """Salva múltiplas traduções em lote usando executemany sob RLock em uma única transação.

        Aceita tanto um dicionário `{texto_original: texto_traduzido}` (usando `src_lang` e
        `dest_lang` informados) quanto uma sequência de tuplas `(texto, src_lang, dest_lang, texto_traduzido)`.
        """
        if not itens:
            return

        iteravel: Iterable[tuple[str, str, str, str]]
        if isinstance(itens, Mapping):
            iteravel = ((txt, src_lang, dest_lang, trad) for txt, trad in itens.items())
        else:
            iteravel = itens

        dados = []
        for texto, item_src, item_dest, texto_traduzido in iteravel:
            if texto_traduzido is not None:
                h = self._gerar_hash(texto, item_src, item_dest, provedor=provedor)
                dados.append((h, item_src, item_dest, texto_traduzido))

        if not dados:
            return

        with self._lock, closing(self._get_connection()) as conn, conn:
            conn.executemany('''
                INSERT OR REPLACE INTO traducoes
                (hash_origem, src_lang, dest_lang, texto_traduzido)
                VALUES (?, ?, ?, ?)
            ''', dados)

    def salvar_lote(
        self,
        itens: Mapping[str, str] | Sequence[tuple[str, str, str, str]],
        src_lang: str = "auto",
        dest_lang: str = "pt",
        provedor: str = "google",
    ) -> None:
        """Fachada para gravação em lote. Aceita dict {texto: traducao} ou lista de tuplas."""
        self.put_many(itens, src_lang, dest_lang, provedor=provedor)

    def contar_traducoes(self) -> int:
        """Retorna o número total de traduções armazenadas no cache."""
        with closing(self._get_connection()) as conn:
            cursor = conn.execute("SELECT COUNT(*) FROM traducoes")
            row = cursor.fetchone()
            return row[0] if row else 0

    def obter_tamanho_bytes(self) -> int:
        """Retorna o tamanho do arquivo SQLite do cache em bytes."""
        if os.path.exists(self.db_path):
            return os.path.getsize(self.db_path)
        return 0

    def limpar_tudo(self):
        """Remove todos os registros do cache, executa checkpoint do WAL e VACUUM para otimizar espaço."""
        with self._lock, closing(self._get_connection()) as conn:
            conn.execute("DELETE FROM traducoes;")
            conn.commit()
            try:
                conn.execute("PRAGMA wal_checkpoint(TRUNCATE);")
            except Exception:
                pass
            conn.isolation_level = None
            conn.execute("VACUUM;")
            try:
                conn.execute("PRAGMA wal_checkpoint(TRUNCATE);")
            except Exception:
                pass


# Alias para o padrão de repositório
RepositorioCacheSqlite = CacheTraducoes



