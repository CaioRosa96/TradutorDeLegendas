import asyncio
import os
import re
import threading
from concurrent.futures import ThreadPoolExecutor

import pysubs2

from .cache import CacheTraducoes
from .config import GerenciadorConfig
from .glossario import GerenciadorGlossario
from .idiomas import Idiomas
from .tradutores import ExcecaoDisjuntorAberto


class ServicoTraducao:
    """Serviço de tradução assíncrona de legendas via Google Translate.

    Processa legendas em lotes concorrentes, com cache em 2 níveis e fallback
    sequencial quando a API retorna quantidade inconsistente de linhas.
    """

    def __init__(
        self,
        logger,
        progress_callback,
        is_cancelled_callback=None,
        engine=None,
        video_filename=None,
        habilitar_auto_alimentar=None,
        cache=None,
    ):
        self._logger = logger
        self._progress_callback = progress_callback
        self._is_cancelled = is_cancelled_callback or (lambda: False)
        self._linhas_processadas = 0
        self._total_linhas = 0
        if habilitar_auto_alimentar is None:
            try:
                from .config_usuario import PreferenciasUsuario
                habilitar_auto_alimentar = bool(PreferenciasUsuario.obter("auto_alimentar_anilist", True))
            except Exception:
                habilitar_auto_alimentar = False
        self._glossary = GerenciadorGlossario(
            video_filename=video_filename,
            habilitar_auto_alimentar=habilitar_auto_alimentar,
        )
        self._cache = cache if cache is not None else CacheTraducoes()

        if engine is None:
            raise ValueError("Um motor de tradução (ITradutor) deve ser fornecido.")
        self._engine = engine
        raw_id_cache = getattr(engine, "identificador_cache", "google")
        self._provedor_cache = raw_id_cache if isinstance(raw_id_cache, str) and raw_id_cache else "google"
        self._linhas_traduzidas_sucesso = 0
        self._disjuntor_disparado = False
        self._lock_stats = threading.Lock()

    @staticmethod
    def _limpar_quebras(texto):
        """Restaura marcadores de quebra de linha \\N e \\n removendo espaços injetados."""
        texto = re.sub(r'\s*\\\s*N\s*', r'\\N', texto)
        texto = re.sub(r'\s*\\\s*n\s*', r'\\n', texto)
        return texto

    @staticmethod
    def _map_lang(iso_639_2):
        """Mapeia os códigos de idioma do MKV para o Google Translate."""
        return Idiomas.para_google(iso_639_2)

    @staticmethod
    def _eh_erro_disjuntor(exc: Exception) -> bool:
        """Identifica de forma unificada exceções originadas pela abertura do Circuit Breaker."""
        msg = str(exc).lower()
        return isinstance(exc, ExcecaoDisjuntorAberto) or "circuit breaker" in msg or "disjuntor" in msg

    @staticmethod
    def _preparar_textos_lote(subs, lote_indices: list[int]) -> list[str]:
        """Normaliza quebras de linha e preserva espaçamento em volta de \\N e \\n."""
        textos = []
        for idx in lote_indices:
            texto = subs[idx].text.replace("\r\n", r"\N").replace("\n", r"\N")
            texto = texto.replace(r"\N", " \\N ").replace(r"\n", " \\n ")
            textos.append(texto)
        return textos

    @staticmethod
    def _normalizar_linhas_traduzidas(texto: str, esperado: int) -> list[str]:
        """Divide a resposta preservando linhas vazias intermediárias e removendo newline final extra."""
        linhas = texto.split("\n")
        if len(linhas) == esperado + 1 and not linhas[-1].strip():
            linhas = linhas[:-1]
        return linhas

    def _avancar_progresso(self, pbar_lock, quantidade: int) -> None:
        """Atualiza o contador global de linhas processadas de forma thread-safe."""
        with pbar_lock:
            self._linhas_processadas += quantidade
            self._progress_callback(self._linhas_processadas, self._total_linhas)

    def _restaurar_originais(self, subs, pares: list[tuple[int, str]]) -> None:
        """Restaura e limpa quebras nos diálogos originais pendentes após erro ou cancelamento."""
        for idx, texto_original in pares:
            subs[idx].text = self._limpar_quebras(texto_original)

    def _cache_get(self, texto: str, src_lang: str, dest_lang: str) -> str | None:
        """Consulta cache unitário preservando assinatura legada quando o provedor é google."""
        if self._provedor_cache in ("", "google"):
            return self._cache.get(texto, src_lang, dest_lang)
        try:
            return self._cache.get(texto, src_lang, dest_lang, provedor=self._provedor_cache)
        except TypeError:
            return self._cache.get(texto, src_lang, dest_lang)

    def _cache_get_many(self, textos: list[str], src_lang: str, dest_lang: str) -> dict:
        """Consulta cache em lote preservando assinatura legada quando o provedor é google."""
        get_many_fn = getattr(self._cache, "get_many", None)
        if not callable(get_many_fn):
            return {}
        if self._provedor_cache in ("", "google"):
            res = get_many_fn(textos, src_lang, dest_lang)
        else:
            try:
                res = get_many_fn(textos, src_lang, dest_lang, provedor=self._provedor_cache)
            except TypeError:
                res = get_many_fn(textos, src_lang, dest_lang)
        return res if isinstance(res, dict) else {}

    def _salvar_cache_seguro(self, texto: str, src_lang: str, dest_lang: str, traducao: str) -> None:
        """Persiste uma tradução unitária no cache em modo best-effort sem abortar o lote."""
        if "TKGLOSS" in texto or "TKGLOSS" in traducao:
            return
        try:
            if self._provedor_cache in ("", "google"):
                self._cache.put(texto, src_lang, dest_lang, traducao)
            else:
                try:
                    self._cache.put(texto, src_lang, dest_lang, traducao, provedor=self._provedor_cache)
                except TypeError:
                    self._cache.put(texto, src_lang, dest_lang, traducao)
        except Exception as e:
            self._logger(f"[Aviso] Falha ao gravar no cache local (ignorada): {e}")

    def _salvar_lote_cache_seguro(self, itens: dict[str, str], src_lang: str, dest_lang: str) -> None:
        """Persiste múltiplas traduções no cache em modo best-effort sem reverter legendas."""
        if not itens or not hasattr(self._cache, "put_many"):
            return
        itens_limpos = {
            k: v for k, v in itens.items()
            if "TKGLOSS" not in k and "TKGLOSS" not in v
        }
        if not itens_limpos:
            return
        try:
            if self._provedor_cache in ("", "google"):
                self._cache.put_many(itens_limpos, src_lang, dest_lang)
            else:
                try:
                    self._cache.put_many(itens_limpos, src_lang, dest_lang, provedor=self._provedor_cache)
                except TypeError:
                    self._cache.put_many(itens_limpos, src_lang, dest_lang)
        except Exception as e:
            self._logger(f"[Aviso] Falha ao gravar lote no cache local (ignorada): {e}")

    async def _tentar_cache_nivel2(
        self, loop, executor, lote_indices, textos_preparados, subs, pbar_lock, src_lang: str, dest_lang: str
    ) -> tuple[bool, list]:
        """Consulta cache individual por linha (Nível 2) e processa hits totais ou parciais."""
        payloads_linhas = [
            self._glossary.proteger(t, id_linha=idx)
            for idx, t in zip(lote_indices, textos_preparados, strict=True)
        ]
        chaves_linhas = [p.texto_mascarado for p in payloads_linhas]
        cache_parcial = self._cache_get_many(chaves_linhas, src_lang, dest_lang)
        if not cache_parcial:
            return False, payloads_linhas

        if all(c in cache_parcial for c in chaves_linhas):
            for idx, p_linha in zip(lote_indices, payloads_linhas, strict=True):
                r_rest = self._glossary.restaurar(cache_parcial[p_linha.texto_mascarado], p_linha)
                subs[idx].text = self._limpar_quebras(r_rest.strip())
            with self._lock_stats:
                self._linhas_traduzidas_sucesso += len(lote_indices)
            self._avancar_progresso(pbar_lock, len(lote_indices))
            return True, payloads_linhas

        pendentes = []
        acertos_parciais = 0
        for idx, p_linha in zip(lote_indices, payloads_linhas, strict=True):
            if p_linha.texto_mascarado in cache_parcial:
                r_rest = self._glossary.restaurar(cache_parcial[p_linha.texto_mascarado], p_linha)
                subs[idx].text = self._limpar_quebras(r_rest.strip())
                acertos_parciais += 1
            else:
                pendentes.append((idx, p_linha))

        if pendentes:
            await self._traduzir_sublote_pendente(
                loop, executor, lote_indices, pendentes, acertos_parciais, subs, src_lang, dest_lang
            )
            self._avancar_progresso(pbar_lock, len(lote_indices))
            return True, payloads_linhas

        return False, payloads_linhas

    async def _traduzir_sublote_pendente(
        self, loop, executor, lote_indices, pendentes, acertos_parciais: int, subs, src_lang: str, dest_lang: str
    ) -> None:
        """Traduz apenas as linhas inéditas de um lote parcialmente presente no cache."""
        try:
            sub_bloco = "\n".join(p.texto_mascarado for _, p in pendentes)
            sub_trad = await loop.run_in_executor(
                executor, self._engine.translate, sub_bloco, src_lang, dest_lang
            )
            sub_linhas = self._normalizar_linhas_traduzidas(sub_trad, len(pendentes))
            if len(sub_linhas) == len(pendentes):
                novos_lote = {}
                for (idx, p_linha), linha_bruta in zip(pendentes, sub_linhas, strict=True):
                    r_rest = self._glossary.restaurar(linha_bruta, p_linha)
                    f_limpa = self._limpar_quebras(r_rest.strip())
                    subs[idx].text = f_limpa
                    if not p_linha.possui_tokens and p_linha.texto_mascarado:
                        novos_lote[p_linha.texto_mascarado] = f_limpa
                self._salvar_lote_cache_seguro(novos_lote, src_lang, dest_lang)
                with self._lock_stats:
                    self._linhas_traduzidas_sucesso += len(lote_indices)
                return
        except Exception as e:
            if self._eh_erro_disjuntor(e):
                with self._lock_stats:
                    self._disjuntor_disparado = True
                    self._linhas_traduzidas_sucesso += acertos_parciais
                self._restaurar_originais(subs, [(idx_p, p_p.texto_original) for idx_p, p_p in pendentes])
                return

        await self._executar_fallback_pendentes(
            loop, executor, pendentes, acertos_parciais, subs, src_lang, dest_lang
        )

    async def _executar_fallback_pendentes(
        self, loop, executor, pendentes, acertos_parciais: int, subs, src_lang: str, dest_lang: str
    ) -> None:
        """Executa fallback item a item apenas para as linhas pendentes preservando acertos prévios."""
        with self._lock_stats:
            self._linhas_traduzidas_sucesso += acertos_parciais

        pausa = getattr(GerenciadorConfig, "PAUSA_FALLBACK_SEGUNDOS", 0.5)
        for pos_p, (idx_pend, p_pend) in enumerate(pendentes):
            if self._is_cancelled():
                self._restaurar_originais(subs, [(i, p.texto_original) for i, p in pendentes[pos_p:]])
                break
            try:
                r_pend = await loop.run_in_executor(
                    executor, self._engine.translate, p_pend.texto_mascarado, src_lang, dest_lang
                )
            except Exception as e:
                if self._eh_erro_disjuntor(e):
                    with self._lock_stats:
                        self._disjuntor_disparado = True
                    self._restaurar_originais(subs, [(i, p.texto_original) for i, p in pendentes[pos_p:]])
                    break
                subs[idx_pend].text = self._limpar_quebras(p_pend.texto_original)
                continue

            if not p_pend.possui_tokens:
                self._salvar_cache_seguro(p_pend.texto_mascarado, src_lang, dest_lang, r_pend)
            r_rest_pend = self._glossary.restaurar(r_pend, p_pend)
            subs[idx_pend].text = self._limpar_quebras(r_rest_pend)
            with self._lock_stats:
                self._linhas_traduzidas_sucesso += 1
            await asyncio.sleep(pausa)

    async def _executar_fallback_sequencial(
        self, loop, executor, lote_indices, textos_preparados, subs, src_lang: str, dest_lang: str
    ) -> None:
        """Executa fallback linha a linha para o lote inteiro em caso de dessincronia."""
        self._logger("[Aviso] Dessincronia no lote. Executando fallback sequencial...")
        pausa = getattr(GerenciadorConfig, "PAUSA_FALLBACK_SEGUNDOS", 0.5)

        for pos, (idx, texto) in enumerate(zip(lote_indices, textos_preparados, strict=True)):
            if self._is_cancelled():
                self._restaurar_originais(subs, list(zip(lote_indices[pos:], textos_preparados[pos:], strict=True)))
                break

            payload_linha = self._glossary.proteger(texto, id_linha=idx)
            texto_protegido = payload_linha.texto_mascarado
            r = self._cache_get(texto_protegido, src_lang, dest_lang)
            consultou_rede = False

            if not r:
                try:
                    r = await loop.run_in_executor(
                        executor, self._engine.translate, texto_protegido, src_lang, dest_lang
                    )
                    consultou_rede = True
                except Exception as e:
                    if self._eh_erro_disjuntor(e):
                        with self._lock_stats:
                            self._disjuntor_disparado = True
                        self._restaurar_originais(subs, list(zip(lote_indices[pos:], textos_preparados[pos:], strict=True)))
                        break
                    subs[idx].text = self._limpar_quebras(texto)
                    continue
                if not payload_linha.possui_tokens:
                    self._salvar_cache_seguro(texto_protegido, src_lang, dest_lang, r)

            r_restaurado = self._glossary.restaurar(r, payload_linha)
            subs[idx].text = self._limpar_quebras(r_restaurado)
            with self._lock_stats:
                self._linhas_traduzidas_sucesso += 1

            if self._is_cancelled():
                self._restaurar_originais(subs, list(zip(lote_indices[pos + 1:], textos_preparados[pos + 1:], strict=True)))
                break
            if consultou_rede:
                await asyncio.sleep(pausa)

    async def _traduzir_lote(self, executor, semaforo, lote_indices, subs, pbar_lock, src_lang="auto", dest_lang="pt"):
        """Traduz um lote de linhas de legenda de forma assíncrona."""
        if self._is_cancelled():
            return

        loop = asyncio.get_running_loop()
        textos_preparados = self._preparar_textos_lote(subs, lote_indices)
        bloco = "\n".join(textos_preparados)
        payload_bloco = self._glossary.proteger(bloco, id_linha=0)
        bloco_protegido = payload_bloco.texto_mascarado

        async with semaforo:
            if self._is_cancelled():
                return
            try:
                traduzido_cache = self._cache_get(bloco_protegido, src_lang, dest_lang)
                payloads_linhas = None

                if traduzido_cache:
                    traduzido: str = traduzido_cache
                else:
                    tratado_n2, payloads_linhas = await self._tentar_cache_nivel2(
                        loop, executor, lote_indices, textos_preparados, subs, pbar_lock, src_lang, dest_lang
                    )
                    if tratado_n2:
                        return

                    traduzido_bruto = await loop.run_in_executor(
                        executor, self._engine.translate, bloco_protegido, src_lang, dest_lang
                    )
                    if traduzido_bruto is None:
                        raise RuntimeError("Motor de tradução retornou resposta nula.")
                    traduzido = str(traduzido_bruto)
                    if not payload_bloco.possui_tokens:
                        self._salvar_cache_seguro(bloco_protegido, src_lang, dest_lang, traduzido)

                traduzido_restaurado = self._glossary.restaurar(traduzido, payload_bloco)
                linhas_retornadas = self._normalizar_linhas_traduzidas(traduzido_restaurado, len(lote_indices))
                frases_limpas = [self._limpar_quebras(f.strip()) for f in linhas_retornadas]

                if len(frases_limpas) == len(lote_indices):
                    for idx, frase_limpa in zip(lote_indices, frases_limpas, strict=True):
                        subs[idx].text = frase_limpa
                    with self._lock_stats:
                        self._linhas_traduzidas_sucesso += len(lote_indices)
                    if payloads_linhas:
                        novos_individuais = {
                            p_linha.texto_mascarado: frase_limpa
                            for p_linha, frase_limpa in zip(payloads_linhas, frases_limpas, strict=True)
                            if not p_linha.possui_tokens and p_linha.texto_mascarado
                        }
                        self._salvar_lote_cache_seguro(novos_individuais, src_lang, dest_lang)
                else:
                    await self._executar_fallback_sequencial(
                        loop, executor, lote_indices, textos_preparados, subs, src_lang, dest_lang
                    )
            except Exception as e:
                if self._eh_erro_disjuntor(e):
                    with self._lock_stats:
                        self._disjuntor_disparado = True
                self._logger(f"[Erro Crítico] Lote ignorado. Motivo: {e}")
                self._restaurar_originais(subs, list(zip(lote_indices, textos_preparados, strict=True)))

        self._avancar_progresso(pbar_lock, len(lote_indices))

    async def pipeline(self, origem, destino, idioma_preferido="auto", idioma_destino="pt", idioma_origem=None) -> bool:
        """Pipeline completo: carrega legenda, traduz todos os lotes e salva.

        Args:
            origem: Caminho do arquivo de legenda original.
            destino: Caminho do arquivo de legenda traduzida.
            idioma_preferido: Idioma de origem (ex: 'eng', 'fra').
            idioma_destino: Idioma de destino (ex: 'pt', 'en').
            idioma_origem: Alias opcional para idioma_preferido.

        Returns:
            bool: True se o arquivo foi traduzido e salvo com sucesso; False caso contrário.
        """
        dest_norm = Idiomas.normalizar_destino(idioma_destino)
        if not dest_norm:
            raise ValueError(f"Idioma de destino invalido ou nao suportado: '{idioma_destino}'")

        src_efetivo = idioma_origem or idioma_preferido or "auto"
        src_lang = self._map_lang(src_efetivo)

        self._logger(f"Carregando legendas de {os.path.basename(origem)}...")
        try:
            subs = pysubs2.load(origem)
        except Exception as e:
            self._logger(f"Erro ao carregar legenda com pysubs2: {e}")
            raise

        indices_map = [i for i, event in enumerate(subs) if event.text.strip()]
        self._total_linhas = len(indices_map)
        self._linhas_processadas = 0
        with self._lock_stats:
            self._linhas_traduzidas_sucesso = 0
            self._disjuntor_disparado = False

        self._logger(f"Total de diálogos encontrados: {self._total_linhas}")
        self._progress_callback(0, self._total_linhas)

        lotes = self._montar_lotes(subs, indices_map)
        semaforo = asyncio.Semaphore(GerenciadorConfig.MAX_CONCORRENTE)
        pbar_lock = threading.Lock()

        with ThreadPoolExecutor(max_workers=GerenciadorConfig.MAX_CONCORRENTE) as executor:
            tasks = [self._traduzir_lote(executor, semaforo, lote, subs, pbar_lock, src_lang, dest_norm) for lote in lotes]
            await asyncio.gather(*tasks)

        if self._is_cancelled():
            self._logger("[AVISO] Tradução abortada pelo usuário.")
            return False

        if self._disjuntor_disparado:
            self._logger("[ERRO CRÍTICO] Tradução interrompida: Circuit Breaker disparado.")
            raise ExcecaoDisjuntorAberto("Circuit Breaker ABERTO: Abortando para evitar banimentos.")

        if self._total_linhas > 0 and self._linhas_traduzidas_sucesso == 0:
            self._logger("[ERRO CRÍTICO] Falha total: nenhuma linha pôde ser traduzida com sucesso.")
            raise RuntimeError("Falha total na tradução: nenhuma linha foi traduzida.")

        self._logger("Salvando arquivo de legendas traduzido...")
        self._salvar_legenda_atomico(subs, destino)
        return True

    @staticmethod
    def _montar_lotes(subs, indices_map: list[int]) -> list[list[int]]:
        """Agrupa índices respeitando simultaneamente limite de linhas e orçamento de caracteres."""
        max_linhas = max(1, int(getattr(GerenciadorConfig, "TAMANHO_LOTE", 40)))
        max_chars = max(200, int(getattr(GerenciadorConfig, "LIMITE_CARACTERES_LOTE", 3500)))
        lotes: list[list[int]] = []
        lote_atual: list[int] = []
        chars_atual = 0

        for idx in indices_map:
            tam_linha = len(subs[idx].text) + 1
            if lote_atual and (len(lote_atual) >= max_linhas or chars_atual + tam_linha > max_chars):
                lotes.append(lote_atual)
                lote_atual = [idx]
                chars_atual = tam_linha
            else:
                lote_atual.append(idx)
                chars_atual += tam_linha

        if lote_atual:
            lotes.append(lote_atual)
        return lotes

    @staticmethod
    def _salvar_legenda_atomico(subs, destino: str) -> None:
        """Salva a legenda em arquivo temporário com a mesma extensão e promove via os.replace."""
        base_dest, ext_dest = os.path.splitext(destino)
        ext_efetiva = ext_dest if ext_dest else ".srt"
        destino_tmp = f"{base_dest}.tmp_{os.getpid()}_{threading.get_ident()}{ext_efetiva}"
        try:
            subs.save(destino_tmp)
            os.replace(destino_tmp, destino)
        except Exception:
            if os.path.isfile(destino_tmp):
                try:
                    os.remove(destino_tmp)
                except OSError:
                    pass
            raise
