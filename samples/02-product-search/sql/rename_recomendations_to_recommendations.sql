-- Corrige o nome da tabela em bancos criados antes da renomeação (recomendations -> recommendations).
-- Pode rodar mais de uma vez. Em banco novo não é necessário: create_tables.sql já usa o nome certo.
-- Se o banco também não tiver a coluna product_id, rode este script antes de
-- add_product_id_to_recommendations.sql.

ALTER TABLE IF EXISTS recomendations RENAME TO recommendations;
ALTER INDEX IF EXISTS ix_recomendations_product_id RENAME TO ix_recommendations_product_id;
