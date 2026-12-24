# Acolher · API de agendamento

API REST em **ASP.NET Core (.NET 10)** que faz o agendamento de sessões da clínica de psicologia
**fictícia** Acolher. É o back-end do site [Acolher · Clínica de Psicologia](https://github.com/anagreghi/clinica-psicologia),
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
| `POST` | `/api/painel/login` | Troca usuário (`adm` ou id do profissional) e senha por um token de 8 horas |
| `GET` | `/api/painel/agendamentos?de=&ate=&profissionalId=` | Sessões do período, com os dados do paciente |
| `POST` | `/api/painel/agendamentos/{protocolo}/cancelar` | Cancela pela clínica, sem prazo mínimo |
| `GET` | `/api/painel/bloqueios` | Períodos sem atendimento, de hoje em diante |
| `POST` | `/api/painel/bloqueios` | Bloqueia datas (dia inteiro ou faixa de horas) |
| `DELETE` | `/api/painel/bloqueios/{id}` | Remove o bloqueio e reabre os horários |

Horário bloqueado some da disponibilidade e recusa reserva. Sessões já marcadas no período não são
canceladas: a resposta informa quantas são, para a equipe decidir.

A senha da administração vem de `Painel:Senha` e a de cada profissional, de `Painel:Senhas:{id}` (no Render,
`Painel__Senha` e `Painel__Senhas__marina`, `__rafael`, `__beatriz`). Quem não tem senha configurada não entra.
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
- **Limites de uso**: novos agendamentos por minuto e por dia para cada visitante, e senhas erradas do painel
  por usuário, somando todos os endereços. Quem já entrou da mesma rede não é bloqueado, para que ninguém consiga
  trancar a equipe do lado de fora. As contagens ficam na memória e zeram quando o serviço reinicia.
- **CORS** restrito ao site e `TimeProvider` injetado (os testes
  controlam o relógio)

## Testes

70 testes com xUnit: regras unitárias e **testes de integração** com `WebApplicationFactory`, que
sobem a API em memória com um banco SQLite isolado e relógio fixo (`FakeTimeProvider`).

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
`https://anagreghi.github.io` para chamar a API (CORS).

> No plano gratuito o serviço "dorme" após um tempo sem acesso: a primeira requisição demora
> cerca de 1 minuto, e o disco não é persistente (os agendamentos voltam ao zero quando o serviço reinicia),
> o que basta para uma demonstração.

O GitHub Actions (`.github/workflows/ci.yml`) roda os testes e o build da imagem Docker a cada push.
