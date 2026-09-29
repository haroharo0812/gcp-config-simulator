/* ============================================================
   既存の GcpConfigSimDb に「基準通貨 (USD) の併記」用の列を足す差分適用。

     sqlcmd -S .\SQLEXPRESS -E -b -I -f 65001 -v DbName=GcpConfigSimDb -i db\04_migration_base_currency.sql

   Google Cloud の定価は USD 建てで、JPY は換算値にあたる。
   保存した構成でも両方を残せるよう、ヘッダーとノードに基準通貨の金額を持たせる。
   何度実行しても同じ結果になる。
   ============================================================ */
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO

USE [$(DbName)];
GO

SET QUOTED_IDENTIFIER ON;
GO

IF COL_LENGTH('dbo.t_architecture', 'base_currency_code') IS NULL
BEGIN
    ALTER TABLE dbo.t_architecture
        ADD base_currency_code NCHAR(3) NOT NULL
            CONSTRAINT df_t_architecture_basecur DEFAULT N'USD';
    PRINT N'added t_architecture.base_currency_code';
END
GO

IF COL_LENGTH('dbo.t_architecture', 'base_monthly_total') IS NULL
BEGIN
    ALTER TABLE dbo.t_architecture
        ADD base_monthly_total DECIMAL(19,2) NOT NULL
            CONSTRAINT df_t_architecture_basetotal DEFAULT 0;
    PRINT N'added t_architecture.base_monthly_total';
END
GO

IF COL_LENGTH('dbo.t_architecture_node', 'base_unit_price') IS NULL
BEGIN
    ALTER TABLE dbo.t_architecture_node
        ADD base_unit_price DECIMAL(19,6) NOT NULL
            CONSTRAINT df_t_arch_node_baseprice DEFAULT 0;
    PRINT N'added t_architecture_node.base_unit_price';
END
GO

IF COL_LENGTH('dbo.t_architecture_node', 'base_monthly_cost') IS NULL
BEGIN
    ALTER TABLE dbo.t_architecture_node
        ADD base_monthly_cost DECIMAL(19,2) NOT NULL
            CONSTRAINT df_t_arch_node_basecost DEFAULT 0;
    PRINT N'added t_architecture_node.base_monthly_cost';
END
GO

/* 構成一覧でも基準通貨の合計を見せる */
IF OBJECT_ID(N'dbo.v_architecture_summary', 'V') IS NOT NULL DROP VIEW dbo.v_architecture_summary;
GO

CREATE VIEW dbo.v_architecture_summary
AS
SELECT  a.architecture_id,
        a.architecture_name,
        a.description,
        a.currency_code,
        a.base_currency_code,
        a.layout_mode,
        a.monthly_total,
        a.base_monthly_total,
        a.created_at,
        a.updated_at,
        r.arm_region_name,
        r.region_label,
        (SELECT COUNT(*) FROM dbo.t_architecture_node n WHERE n.architecture_id = a.architecture_id) AS node_count,
        (SELECT COUNT(*) FROM dbo.t_architecture_edge e WHERE e.architecture_id = a.architecture_id) AS edge_count,
        (SELECT COUNT(*) FROM dbo.t_architecture_export x WHERE x.architecture_id = a.architecture_id) AS export_count
FROM dbo.t_architecture AS a
LEFT JOIN dbo.m_region AS r ON r.region_id = a.region_id;
GO

PRINT N'migration completed : base currency columns';
GO
