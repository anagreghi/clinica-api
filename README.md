# Acolher · API de agendamento

API REST em **ASP.NET Core (.NET 10)** que faz o agendamento de sessões da clínica de psicologia
**fictícia** Acolher. É o back-end do site [Acolher · Clínica de Psicologia](https://github.com/greghiapm/clinica-psicologia),
feito em Blazor.

Documentação interativa (OpenAPI + Scalar) em `/docs`.

## Endpoints

| Método | Rota | O que faz |
|---|---|---|
| GET | `/api/servicos` | Atendimentos oferecidos (duração, valor, se permite online) |
| GET | `/api/profissionais` | Equipe, serviços que cada um atende e expediente |
| GET | `/api/disponibilidade?servicoId=&profissionalId=&data=` | Horários livres |
| POST | `/api/agendamentos` | Agenda uma sessão e devolve protocolo e código de acesso |
| GET | `/api/agendamentos/{protocolo}` | Consulta (header `X-Codigo-Acesso`) |
| POST | `/api/agendamentos/{protocolo}/cancelar` | Cancela (header `X-Codigo-Acesso`) |
| GET | `/health` | Health check (inclui o banco) |

Exemplos prontos para executar em [`ClinicaApi.http`](ClinicaApi.http).

## Painel da clínica

Em `/painel` no site, cada profissional vê e cancela **só as próprias sessões**; a administração vê todas.
A restrição é feita na API, não na tela: a sessão de outro profissional responde 404. Rotas:

| Método | Rota | O que faz |
| --- | --- | --- |
| `POST` | `/api/painel/passkeys/entrar/opcoes` | Desafio para entrar com passkey, sem digitar usuário |
| `POST` | `/api/painel/passkeys/entrar` | Entra com a passkey e recebe o token |
| `POST` | `/api/painel/login` | Alternativa: entra com usuário (`adm` ou id do profissional) e senha |
| `POST` | `/api/painel/reautenticar` | Confirma a identidade com a senha, sem criar sessão nova |
| `POST` | `/api/painel/passkeys/reautenticar/opcoes` e `/reautenticar` | Confirma a identidade com a passkey |
| `POST` | `/api/painel/sair` | Encerra a sessão atual |
| `POST` | `/api/painel/sair-de-todos` | Encerra todas as sessões do usuário* |
| `GET` | `/api/painel/passkeys` | Minhas passkeys |
| `POST` | `/api/painel/passkeys/opcoes` e `/api/painel/passkeys` | Cadastra uma passkey* |
| `DELETE` | `/api/painel/passkeys/{id}` | Remove uma das minhas passkeys* |
| `GET` | `/api/painel/agendamentos?de=&ate=&profissionalId=` | Sessões do período, com os dados do paciente |
| `POST` | `/api/painel/agendamentos/{protocolo}/cancelar` | Cancela pela clínica, sem prazo mínimo* |
| `GET` | `/api/painel/bloqueios` | Períodos sem atendimento, de hoje em diante |
| `POST` | `/api/painel/bloqueios` | Bloqueia datas (dia inteiro ou faixa de horas) |
| `DELETE` | `/api/painel/bloqueios/{id}` | Remove o bloqueio e reabre os horários* |
| `GET` | `/api/painel/registro?quantidade=` | Últimos eventos do registro de segurança (só a administração) |

\* Ação sensível: exige senha ou passkey confirmada nos últimos 10 minutos. Sem isso, a resposta é 401 com
`"type": "reautenticacao"` no Problem Details; o site pede a confirmação e repete a ação.

Horário bloqueado some da disponibilidade e recusa reserva. Sessões já marcadas no período não são
canceladas: a resposta informa quantas são, para a equipe decidir.

A senha da administração vem de `Painel:Senha` e a de cada profissional, de `Painel:Senhas:{id}` (no Render,
`Painel__Senha` e `Painel__Senhas__marina`, `__rafael`, `__beatriz`). Quem não tem senha configurada não entra,
nem com passkey. A senha precisa ter **de 15 a 128 caracteres**, sem regra de maiúscula, número ou símbolo e sem
troca periódica obrigatória. Senha curta, longa demais ou que já apareceu em vazamentos fica desligada na subida
(com aviso no log, sem mostrar a senha); a pessoa continua entrando com a passkey que já tiver cadastrado.
No desenvolvimento: `dotnet user-secrets` ou a variável de ambiente `Painel__Senha`.

## Aviso por e-mail

Quando uma sessão é agendada, o profissional recebe um e-mail com serviço, data, modalidade e protocolo.
Os dados do paciente **não** vão no e-mail: ficam só no painel, que exige senha. O envio roda em segundo
plano pela API HTTP da [Brevo](https://www.brevo.com), e uma falha nele não afeta o agendamento.

| Variável | Valor |
| --- | --- |
| `Notificacao__ApiKey` | Chave da API da Brevo |
| `Notificacao__Remetente` | Endereço verificado na Brevo |
| `Notificacao__EmailPadrao` | Recebe os avisos de quem não tem e-mail próprio |
| `Notificacao__Emails__marina` (`rafael`, `beatriz`) | Opcional: e-mail de cada profissional |

Sem chave ou remetente, o aviso fica desligado.

## Segurança

O que a API aplica, item a item do padrão de segurança dos projetos (OWASP Top 10:2025, ASVS 5.0 nível 2,
NIST SP 800-63B-4 e LGPD).

**1. Login**
- **Passkey (WebAuthn/FIDO2) é a entrada principal**, com o pacote `Fido2` 4.3.3: credencial descobrível (entra
  sem digitar usuário), verificação do usuário obrigatória (biometria, PIN ou senha do aparelho) e atestado
  `none`. O desafio fica no servidor por 5 minutos, vale uma vez só e só para a finalidade de quando foi criado
  (entrar, cadastrar ou confirmar a identidade). O banco guarda só a chave pública, o contador e um identificador
  aleatório da pessoa, nunca o nome de usuário.
- Cadastrar passkey exige estar logado e ter confirmado a identidade nos últimos 10 minutos; remover, só a própria.
- **Senha é a alternativa**: de 15 a 128 caracteres, sem regras de composição e sem troca forçada. Na subida,
  cada senha configurada é conferida no **Have I Been Pwned** pela API de faixa (k-anonymity: só os 5 primeiros
  caracteres do SHA-1 saem do servidor, com `Add-Padding`, espera máxima de 3 s). Se a consulta falhar, a senha
  continua valendo e fica um aviso no log; se aparecer em vazamento, é desligada.
- Na memória, a senha fica só como hash **Argon2id** (19 MiB, 2 passagens), comparado em tempo constante.
- **Bloqueio por usuário**: 10 senhas erradas em 15 minutos bloqueiam a entrada com senha desse usuário por
  15 minutos (429). A passkey continua entrando, e é ela a saída para quem foi trancado do lado de fora (não há
  exceção por rede conhecida). Usuário inexistente recebe exatamente as mesmas respostas. Cada tentativa é contada
  antes de a senha ser conferida, então tentativas simultâneas não passam do limite, e a senha certa não apaga os
  erros anteriores. Continua valendo o limite por IP: 5 tentativas por minuto.
- SMS não é usado em nenhuma etapa.

**2. Acesso mínimo**
- Toda rota do painel passa pela conferência da sessão; a permissão é conferida **no servidor, em cada pedido e
  em cada registro**: o profissional só vê, cancela e bloqueia a própria agenda (o filtro está na consulta ao
  banco; o registro de outro responde 404). Passkeys só da própria pessoa; registro de segurança só da administração.

**3. Sessão**
- Token **opaco de 256 bits** (`RandomNumberGenerator`). O servidor guarda só o **SHA-256** dele, em memória, com
  usuário, criação, último uso, última confirmação de identidade e método (senha ou passkey).
- Vence com **15 minutos sem uso** e, em qualquer caso, **12 horas** depois da entrada.
- **Reautenticação** (senha ou passkey nos últimos 10 minutos) antes de: cancelar sessão de paciente, remover
  bloqueio de agenda, cadastrar ou remover passkey e encerrar todas as sessões. A confirmação não cria sessão nova
  nem estende as 12 horas.
- **Sair** encerra a sessão no servidor; **sair de todos os aparelhos** encerra todas as do usuário.
- O site fica em outro domínio (GitHub Pages), então não há cookie: o token vai no header `Authorization` e o site
  o guarda **só na memória** (nunca em `localStorage` nem `sessionStorage`).

**4. Transporte e segredos**
- HTTPS obrigatório (o Render redireciona HTTP para HTTPS) e **HSTS** de 1 ano em todas as respostas.
- Senhas, chave da API de e-mail e demais segredos só em **variável de ambiente** (no `render.yaml`, `generateValue` ou `sync: false`:
  o valor é gerado ou digitado no Render e não fica no repositório).

**5. Registro de segurança**
- Tabela `EventosDeSeguranca` **só-inclusão**: gatilhos do SQLite recusam `UPDATE` e `DELETE`, e cada evento guarda
  o hash do anterior (`hash = SHA-256(hashAnterior + conteúdo canônico)`). Apagar ou alterar um evento por fora
  quebra a corrente.
- Eventos: entrada ok e com falha, bloqueio de acesso, saída, saída de todos, passkey cadastrada, removida e usada,
  reautenticação, cancelamento pela clínica e bloqueio de agenda criado e removido.
- Nunca grava senha, token, nem nome, telefone ou e-mail de paciente (o cancelamento guarda só o protocolo). O
  usuário digitado numa tentativa só é gravado se existir: às vezes é a senha digitada no campo errado.
- A corrente é **conferida a cada subida** (erro no log se estiver quebrada) e em `GET /api/painel/registro`,
  rota só da administração.

**6. Código e dependências**
- Versões de pacotes fixas no `.csproj`; actions do GitHub travadas pelo commit.
- No CI: testes; `dotnet list package --vulnerable --include-transitive`, que **falha com qualquer pacote
  vulnerável**; **CodeQL** (`security-extended`); **gitleaks** no histórico inteiro; **SBOM CycloneDX** da imagem
  como artefato; **Dependabot** para NuGet, GitHub Actions e Docker.
- Consultas pelo EF Core, sempre parametrizadas.

**7. Configuração**
- Cabeçalhos em todas as respostas: `Strict-Transport-Security`, `X-Content-Type-Options: nosniff`,
  `Referrer-Policy: no-referrer`, `X-Frame-Options: DENY`, `Permissions-Policy` com tudo desligado e
  `Cross-Origin-Opener-Policy: same-origin`.
- Nas rotas `/api`: `Content-Security-Policy: default-src 'none'; frame-ancestors 'none'`; nas do painel e nas de
  agendamento (dados do paciente e código de acesso), `Cache-Control: no-store`.
- Na documentação (`/docs`): CSP própria, sem `'unsafe-inline'` em script. O único script inline da página (a
  configuração do Scalar) é liberado pelo **hash SHA-256 calculado sobre o HTML servido**; as fontes padrão do
  Scalar estão desligadas, então nada é buscado fora da API. Estilo inline é liberado só nessa página, porque o
  Scalar injeta o próprio CSS em elementos `<style>` (estilo não executa código).
- **CORS** só para as origens de `Cors:Origens`; erros em Problem Details, sem detalhe interno; limite de pedidos
  por IP em agendamento, login e desafios de passkey.

**8 e 9. Backup e LGPD**
- O painel guarda só o necessário: passkeys (chave pública) e o registro de segurança (usuário da equipe, IP,
  tipo do evento). Os dados de paciente são os do agendamento, com consentimento.
- Na demonstração não há backup: o banco do plano gratuito é apagado ao reiniciar. Em produção valeria: disco
  persistente com backup diário cifrado, registro de segurança copiado para um armazenamento imutável, prazo de
  retenção definido e rotina para atender pedidos de titulares.

### Variáveis de ambiente

No Render: **Environment** do serviço (os nomes já estão no `render.yaml`; os valores secretos são digitados lá).

| Variável | Para quê |
| --- | --- |
| `Painel__Senha`, `Painel__Senhas__{id}` | Senhas da equipe, de 15 a 128 caracteres (já existiam; agora com as regras acima) |
| `Passkeys__RpId` | Domínio do site onde a passkey é usada (o `render.yaml` traz `greghiapm.github.io`). Vazio desliga as passkeys: as rotas respondem 503 e a senha continua |
| `Passkeys__Origens__0` | Endereço exato do site, sem barra no fim (`https://greghiapm.github.io`) |
| `Passkeys__NomeRp` | Nome que o aparelho mostra ao criar a passkey |
| `Painel__TentativasPorMinuto` | Opcional: limite de login por IP (padrão 5) |
| `Painel__DesafiosPorMinuto` | Opcional: limite de desafios de passkey por IP (padrão 20) |

### Limites

- **Banco efêmero no plano gratuito**: o SQLite é apagado quando o serviço reinicia ou dorme. As **passkeys
  somem junto** e precisam ser cadastradas de novo (a senha continua servindo para entrar e cadastrar). O registro
  de segurança também recomeça do zero.
- **Sessões, tentativas erradas e desafios ficam em memória**: reiniciar a API desconecta todo mundo e zera a
  contagem de bloqueio. Funciona com uma instância só; com mais de uma, isso iria para um armazenamento comum.
- **Senhas em variável de ambiente**: ficam em texto no painel do Render e só viram hash dentro da API. Em produção
  valeria um cofre de segredos, ou contas com senha gravada só como hash e troca pela própria pessoa.
- **TLS** é controlado pelo Render (API) e pelo GitHub Pages (site): versões de protocolo e certificados não estão
  sob controle deste código.
- **Sem pentest nem DAST**: a cobertura vem dos testes automatizados e da análise estática (CodeQL).
- O IP usado nos limites e no registro vem do header do proxy (`Proxy__HeaderIp`); confiar nele só faz sentido atrás
  do proxy. Valor que não seja um IP válido é ignorado, e em IPv6 os limites contam a rede /64 inteira.

## Regras de negócio

- Horários gerados pelo **expediente** de cada profissional, pela **duração** do serviço e por um
  **intervalo** obrigatório entre sessões
- Uma sessão longa bloqueia todos os horários que se sobrepõem a ela (e ao intervalo)
- **Feriados nacionais** fixos e móveis (Carnaval, Sexta-feira Santa e Corpus Christi, calculados pela Páscoa)
- Antecedência mínima de 12 h, agenda aberta por 21 dias e cancelamento até 24 h antes
  (configurável em `appsettings.json`, validado na inicialização)
- Até 5 sessões marcadas por visitante a cada 24 h (`Agenda:AgendamentosPorDia`)
- Serviços somente presenciais recusam a modalidade online
- Todos os horários estão no fuso da clínica (`America/Sao_Paulo`), não no fuso do servidor

## Decisões técnicas

- **Minimal APIs** com `TypedResults`, então a documentação OpenAPI sai dos próprios tipos de retorno
- **EF Core + SQLite** com migrations e dados iniciais (`HasData`)
- **Sem reserva dupla**: a verificação e a gravação passam por uma trava, e um **índice único filtrado**
  (`ProfissionalId + Inicio` onde `Status = 'Confirmado'`) barra o que escapar. Há um teste que dispara
  5 reservas simultâneas do mesmo horário e confere que só uma vence.
- **Código de acesso** em vez de login: gerado com `RandomNumberGenerator`, guardado só como **hash
  SHA-256** e comparado em tempo constante. Protocolo inexistente e código errado devolvem a mesma resposta
  (404), para não revelar quais protocolos existem.
- Erros no padrão **Problem Details (RFC 9457)**: 400 com erros por campo, 404, 409 (horário ocupado),
  422 (cancelamento fora do prazo)
- **Limites de uso**: novos agendamentos por minuto e por dia para cada visitante (IP, ou a rede /64 em IPv6),
  login e desafios de passkey por IP, e senhas erradas do painel por usuário, somando todos os endereços (veja
  Segurança). As contagens ficam na memória e zeram quando o serviço reinicia.
- **CORS** restrito ao site e `TimeProvider` injetado (os testes controlam o relógio, inclusive os prazos da sessão)

## Testes

144 testes com xUnit: regras unitárias e **testes de integração** com `WebApplicationFactory`, que
sobem a API em memória com um banco SQLite isolado e relógio fixo (`FakeTimeProvider`). Os de segurança cobrem
sessão (15 minutos parado, 12 horas, sair e sair de todos), senha curta e vazada desligadas (com o Have I Been
Pwned simulado: os testes não saem para a internet), bloqueio por usuário com a mesma resposta para quem não
existe, reautenticação nas rotas sensíveis, passkeys com um **autenticador de software** (chave P-256 gerada no
teste, `authenticatorData`, `clientDataJSON` e atestado `none` montados à mão) e as recusas (origem e RP ID
errados, desafio reusado ou vencido, sem verificação do usuário), cabeçalhos e CSP, a corrente do registro e a
detecção de adulteração, a permissão por profissional e os limites de uso (por dia, por usuário, tentativas
simultâneas, rede /64 em IPv6). As senhas dos testes são geradas a cada execução.

```bash
dotnet test
```

## Rodar localmente

Requer o [.NET SDK 10](https://dotnet.microsoft.com/download).

```bash
dotnet run --project src/ClinicaApi      # http://localhost:5190/docs
```

O banco `clinica.db` é criado e migrado ao iniciar.

## Publicação gratuita (Render)

O repositório tem `Dockerfile` e `render.yaml`. No [Render](https://render.com): **New → Blueprint**,
escolha o repositório e confirme. O `render.yaml` já libera o site
`https://greghiapm.github.io` para chamar a API (CORS).

> No plano gratuito o serviço "dorme" após um tempo sem acesso: a primeira requisição demora
> cerca de 1 minuto, e o disco não é persistente (os agendamentos voltam ao zero quando o serviço reinicia),
> o que basta para uma demonstração.

O GitHub Actions roda a cada push os testes, a varredura de pacotes vulneráveis, o gitleaks, o build da imagem
Docker com o SBOM (`.github/workflows/ci.yml`) e o CodeQL (`.github/workflows/codeql.yml`).
