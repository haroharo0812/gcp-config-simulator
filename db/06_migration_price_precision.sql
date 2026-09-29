/* =====================================================================
   06_migration_price_precision.sql
   単価の桁を DECIMAL(19,6) から DECIMAL(28,12) へ広げる。

   Google Cloud の単価は nanos (10 億分の 1) 単位で返るため、小数 6 桁では足りない。
   小数 6 桁だと単価が 0 に丸まり、月額概算まで 0 になってしまう。

   すでに 01_schema.sql を流し直した環境では実行不要。
   ===================================================================== */
USE [$(DbName)];
GO

/* retail_price は ix_t_service_price_lookup の INCLUDE 列なので、
   いったん索引を落としてから型を変え、同じ定義で作り直す。 */
DROP INDEX ix_t_service_price_lookup ON dbo.t_service_price;
GO

ALTER TABLE dbo.t_service_price ALTER COLUMN retail_price       DECIMAL(28,12) NOT NULL;
ALTER TABLE dbo.t_service_price ALTER COLUMN unit_price         DECIMAL(28,12) NOT NULL;
ALTER TABLE dbo.t_service_price ALTER COLUMN tier_minimum_units DECIMAL(28,12) NOT NULL;
GO

CREATE INDEX ix_t_service_price_lookup
    ON dbo.t_service_price (service_id, region_id, currency_code, price_type)
    INCLUDE (retail_price, unit_of_measure, sku_name);
GO

ALTER TABLE dbo.t_architecture_node ALTER COLUMN unit_price      DECIMAL(28,12) NOT NULL;
ALTER TABLE dbo.t_architecture_node ALTER COLUMN base_unit_price DECIMAL(28,12) NOT NULL;
GO

PRINT 'price precision migration completed';
GO
