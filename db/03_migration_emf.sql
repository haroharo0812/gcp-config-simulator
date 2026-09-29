/* ============================================================
   既存の GcpConfigSimDb に EMF 書き出しを許可する差分適用。

     sqlcmd -S .\SQLEXPRESS -E -b -I -f 65001 -v DbName=GcpConfigSimDb -i db\03_migration_emf.sql

   01_schema.sql を流し直すとデータが消えるため、
   取得済みの価格・アイコン・保存済み構成を残したまま更新する用。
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

IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'ck_t_arch_export_format')
BEGIN
    ALTER TABLE dbo.t_architecture_export DROP CONSTRAINT ck_t_arch_export_format;
    PRINT N'dropped old constraint';
END
GO

ALTER TABLE dbo.t_architecture_export WITH CHECK
    ADD CONSTRAINT ck_t_arch_export_format CHECK (export_format IN (N'PNG', N'SVG', N'EMF'));
GO

PRINT N'migration completed : EMF export allowed';
GO
