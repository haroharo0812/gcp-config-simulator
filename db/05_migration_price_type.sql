/* =====================================================================
   05_migration_price_type.sql
   price_type の既定値を 'Consumption' から 'OnDemand' に変える。

   Cloud Billing Catalog API は従量課金を "OnDemand"、確約利用を "Commit1Yr" などと表す。
   Azure 版から引き継いだ 'Consumption' のままだと、
   一覧の代表価格が 1 件も引けない。

   すでに 01_schema.sql を流し直した環境では実行不要。
   ===================================================================== */
USE [$(DbName)];
GO

IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = N'df_t_service_price_type')
BEGIN
    ALTER TABLE dbo.t_service_price DROP CONSTRAINT df_t_service_price_type;
    ALTER TABLE dbo.t_service_price
        ADD CONSTRAINT df_t_service_price_type DEFAULT N'OnDemand' FOR price_type;
END
GO

/* 旧版が入れた行を読み替える。取り直せば上書きされるが、
   取り直さずに使い続けても代表価格が出るようにしておく。 */
UPDATE dbo.t_service_price
SET price_type = N'OnDemand'
WHERE price_type = N'Consumption';
GO

PRINT 'price_type migration completed';
GO
