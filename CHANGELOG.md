# Changelog

## 0.4.0

### Novidades

- **Lotes assíncronos de CNPJ**: `Cnpj.CriarLoteAsync` (até 10.000 CNPJs na base local) e `Cnpj.CriarLoteTempoRealAsync` (até 500, em tempo real), por lista ou por CSV (`CriarLoteCsvAsync`, `CriarLoteTempoRealCsvAsync`), com `Referencia`, `PermitirParcial` e Idempotency-Key (informada ou gerada pelo SDK).
- **Recurso `Jobs`**: listar, obter, listar e iterar os itens (cursor), baixar o resultado em streaming (`jsonl` ou `csv`), cancelar e aguardar o fim com polling e espera crescente.
- **Limites de requisição**: os cabeçalhos `X-RateLimit-Limit`, `-Remaining`, `-Reset` (e, no sandbox, `-Limit-Day` e `-Remaining-Day`) ficam em `client.RateLimit` (última resposta) e `e.RateLimit` nos erros.
- **Verificação de assinatura de webhook** (`X-Nextapi-Signature`): `NextApiWebhooks.VerificarAssinatura`, para o monitoramento e os eventos `job.*`.
- **Erros**: `NextApiAccountSuspendedException` (403, códigos 1026 e 1027, conta suspensa; subclasse do erro de autenticação), `NextApiConflictException` (409) e `NextApiTimeoutException` (tempo-limite de `Jobs.AguardarAsync`); `ActionUrl` em todos os erros (link para comprar créditos, mudar de plano ou regularizar o pagamento); constantes dos códigos 1026 a 1036.

### Mudanças

- `Retry-After` acima de 60 s (o limite diário do sandbox, código 1015) não é mais esperado nem repetido: o erro de limite sobe na hora, com o tempo de espera real (antes, limitado a 60 s).
- 409 vira o erro de conflito, 410 o de não encontrado e 413 o de validação (antes, o erro genérico).
- A criação de lote assíncrono com Idempotency-Key é repetida em falha transitória; sem a chave, nunca. Os lotes síncronos continuam sem repetição.
- Documentação: 1005 e 1006 respondem 400 (eram 405); a classificação, pelo código, não muda.

## 0.3.0

- Monitoramento de empresas (carteira, eventos por polling) e erros 1024/1025.
