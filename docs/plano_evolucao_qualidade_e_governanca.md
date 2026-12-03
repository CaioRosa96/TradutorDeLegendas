# Plano de Evolução de Qualidade, Análise Estática e Governança — TradutorLegendas26

Este plano estabelece a agenda de qualidade estática, cobertura de branches, governança arquitetural e padronização de documentação do **TradutorLegendas26**, atuando de forma **complementar** aos planos já existentes em `docs/`.

---

## 1. Contexto e Linha de Base Empírica

Medição obtida sobre o estado atual do repositório (`tradutor/` e arquivos `.py` versionados):

- **Escala de código-fonte (`tradutor/`):** 51 arquivos `.py` / 9.512 LOC totais (45,1% acima de 200 LOC).
- **Escala e tempo da suíte de testes (`tests/`):** 26 arquivos / 6.463 LOC (`tests/unit/` com 21 arquivos / 5.917 LOC / **361 casos** em **~8,4s**, além do E2E `tests/e2e/test_srt_lote.py` com **`EXIT 0`** para 8 idiomas x 450 diálogos).
- **Cobertura global (`tradutor/`):** **75,26% de linhas** (`5.294 / 7.034`) e **58,73% de branches** (`780 / 1.328`); **0 de 51 arquivos** com 0% de cobertura.
- **Cobertura do núcleo (excluindo `ui/`):** **79,69% de linhas** (`3.699 / 4.642`) e **63,39% de branches** (`715 / 1.128`).
- **Dívida estática mapeada:**
  - `ruff` (`E,F,W`, ign. `E501`) sobre todos os 81 arquivos `.py` versionados: **162 erros** (**145** corrigíveis com `--fix` seguro, **14** com `--unsafe-fixes` [9 espaços em strings multilinha + 5 `F841`] e **3** manuais `E741`; excluindo `alimentar_glossario.py`, o subtotal é **159**).
  - Prévia do `ruff` endurecido (`E,F,W,B,C90,UP,SIM,I`, ign. `E501`): **330 achados** (**256** `--fix` seguros, **44** `--unsafe-fixes` e **30** manuais, incluindo `14 C901`, `10 B905` e `6 B023` em testes).
  - `mypy` (com configuração gradual): **31 erros em 15 arquivos** (de 51 checados), revelando falhas reais de contrato em `tradutor/ui/tema.py` (linha 146), `tradutor/tradutores/google.py` (linha 92) e `tradutor/servico_traducao.py` (linhas 242–295).

> Nota metodológica: como `pytest-cov` ainda não está instalado no `venv/` local, a linha de base de cobertura foi coletada via tracer determinístico da biblioteca padrão (`sys.settrace` + `ast`), que não contabiliza `match`/`case`, `try`/`except` como par explícito nem curto-circuito de `IfExp`/`BoolOp`. A adoção oficial de `pytest-cov --cov-branch` poderá ajustar levemente os percentuais de branch.

### Cobertura Detalhada por Camada (`tradutor/` — 51 arquivos)

| Camada | Arquivos | Linhas Cobertas | % Linhas | Branches Cobertos | % Branches | Leitura Arquitetural |
| :--- | :---: | :---: | :---: | :---: | :---: | :--- |
| `transcritores` | 5 | 411 / 461 | **89,15%** | 71 / 100 | **71,00%** | Motores bem protegidos |
| `estrategias` | 5 | 373 / 421 | **88,60%** | 80 / 104 | **76,92%** | Estratégias SRT/ASS/MKV bem cobertas |
| `tradutores` | 3 | 97 / 113 | **85,84%** | 25 / 32 | **78,12%** | Melhor taxa de branches do projeto |
| `(raiz)` | 25 | 2.818 / 3.647 | **77,27%** | 539 / 892 | **60,43%** | Queda puxada por `manipulador_mkv.py` e interfaces |
| `ui` | 13 | 1.595 / 2.392 | **66,68%** | 65 / 200 | **32,50%** | Forte lacuna em modais (`modal_dependencias`, `modal_tema`, `modal_grimorio`) |

---

## 2. Fronteira com Planos Já Existentes

Para evitar duplicação de escopo, este plano **não repete** itens já detalhados nos planejamentos em curso:

| Documento Existente | Escopo Já Coberto (Não Duplicado Aqui) | Relação com Este Plano |
| :--- | :--- | :--- |
| `docs/plano_v2_9_4_correcoes_e_confiabilidade.md` | Correção de `tests/e2e/test_mkv.py`, `.req_cache` em `iniciar.bat`, extração em `.mp4`/`.webm` e destino de `interface_classica.py` | Este plano complementa a `v2.9.4` adicionando o gate `ruff` + `mypy` no CI |
| `docs/plano_v2_10_0_refatoracao_estrutural.md` | Quebra de `_traduzir_lote()` (CC 79), `executar_cli()` (CC 45), `modal_config.py`, `manipulador_mkv.py` e reorganização de `docs/` | As metas de cobertura de branches da Prioridade P1 caminham junto com essa decomposição |
| `docs/plano_v2_11_0_python313_e_motores_plugaveis.md` | Evolução para Python 3.13+ e desacoplamento de motores de tradução | Beneficia-se da tipagem `mypy` e dos testes de contrato AST definidos aqui |

---

## 3. Prioridade P0 — Higiene Estática (`pyproject.toml`, `ruff` e `mypy`) + Gate no CI

1. **Criar `pyproject.toml` na raiz do projeto:**
   - Configurar `[tool.ruff.lint]` inicialmente com `E, F, W` (ignorando `E501`) e `[tool.mypy]` em modo gradual (`check_untyped_defs`, `warn_unused_ignores`, `no_implicit_optional`).
   - Separar dependências de desenvolvimento (`pytest-cov`, `ruff`, `mypy`) em `[project.optional-dependencies].dev` (ou `requirements-dev.txt`), mantendo `requirements.txt` enxuto para runtime e empacotamento.
2. **Zerar os 162 erros de `ruff` (`E,F,W`):**
   - Aplicar `ruff check --fix` nos **145 erros seguros**.
   - Revisar e resolver os **14 casos `--unsafe-fixes`** (9 espaços em branco em strings multilinha e 5 `F841`).
   - Corrigir manualmente os **3 nomes ambíguos `E741`**.
3. **Zerar os 31 erros de `mypy` em `tradutor/`:**
   - Corrigir os defeitos reais de contrato já expostos pela checagem de tipos:
     - `tradutor/ui/tema.py` (linha 146): `definir_tema(nome_tema: str) -> dict` retornando `None` implicitamente quando o tema não existe.
     - `tradutor/tradutores/google.py` (linha 92): `translate(...) -> str` podendo sair do laço sem `return` caso `_max_retries <= 0`.
     - `tradutor/servico_traducao.py` (linhas 242–295): passagem de `Any | str | None` onde `str` é obrigatório.
4. **Travar `ruff` e `mypy` no CI:**
   - Atualizar `.github/workflows/tests.yml` para executar `ruff check`, `mypy tradutor` e `pytest tests/unit/ -v` a cada push ou pull request.

---

## 4. Prioridade P1 — Cobertura de Branches, Fitness Functions AST, `ruff` Endurecido e E2E

1. **Elevar cobertura de branches nos módulos de maior risco (em sinergia com a `v2.10.0`):**
   - `tradutor/manipulador_mkv.py` (atualmente **59,2% L / 37,9% B**, 72 branches descobertos): atingir **`>= 70%` de branches**.
   - `tradutor/servico_traducao.py` (atualmente **77,8% L / 67,3% B**, 34 branches descobertos): atingir **`>= 80%` de branches**.
   - Camada `tradutor/ui/` (atualmente **66,68% L / 32,50% B**): desacoplar lógica de estado/validação dos modais (`modal_dependencias`, `modal_tema`, `modal_grimorio`) para testá-la sem dependência gráfica.
2. **Criar suíte dedicada `tests/unit/test_arquitetura_ast.py`:**
   - Validar conformidade `Protocol` das 5 portas do sistema (`EscudoTagsPort`, `CacheTraducaoPort`, `InteracaoUsuarioPort`, `BuscadorEntidadesPort` e `ManipuladorMidiaPort`).
   - Proibir chamadas diretas de `subprocess` dentro de `tradutor/ui/`, removendo o vazamento atual em `tradutor/ui/modal_grimorio.py` (linha 232, que chama `subprocess.Popen(["explorer", ...])` diretamente na interface).
3. **Ativar a segunda onda do `ruff` (`B, I, UP, SIM, C901`):**
   - Resolver os achados adicionais (corrigindo os `6 B023` em `tests/unit/` e os `10 B905`) e travar `C901` com teto gradual para novas funções.
4. **Completar a cobertura E2E na esteira:**
   - Integrar um fluxo E2E leve com fake de mídia no CI (`tests.yml`) e execução condicional de `tests/e2e/test_mkv.py`, além de incluir verificação E2E no workflow `.github/workflows/release.yml`.

---

## 5. Prioridade P2 — Enxugamento de `AGENTS.md` e Métricas Objetivas de Coesão

1. **Refatorar `AGENTS.md`:**
   - Compactar `AGENTS.md` (hoje com **20,0 KiB** e um bloco único de 3.285 caracteres na linha 18) para **`<= 12 KiB`**, organizado em decisões arquiteturais (ADRs), glossário de domínio, gotchas e comandos úteis.
2. **Formalizar métricas objetivas de coesão:**
   - Adotar **complexidade ciclomática `CC <= 12`** para funções novas ou refatoradas e **meta explícita de cobertura de branches** via `pytest-cov --cov-branch` (evitando falsa sensação de segurança apenas com cobertura de linhas).

---

## 6. Critérios de Verificação

Ao concluir as etapas deste plano, os comandos abaixo devem executar com sucesso:

```powershell
.\venv\Scripts\pytest.exe tests -v
.\venv\Scripts\python.exe tests\e2e\test_srt_lote.py
.\venv\Scripts\ruff.exe check .
.\venv\Scripts\mypy.exe tradutor
```

Metas objetivas de saída:
- **0 erros** em `ruff check` nos arquivos versionados e **0 erros** em `mypy tradutor`.
- `manipulador_mkv.py` com **`>= 70%` de branches** e `servico_traducao.py` com **`>= 80%` de branches**.
- Suíte `tests/unit/test_arquitetura_ast.py` verde e `tests.yml` executando lint, tipagem e testes automaticamente.
