/* ============================================================
   GcpConfigSimDb : schema
   Google Cloud Configuration Simulation System
   ============================================================ */
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO

IF DB_ID(N'$(DbName)') IS NULL
BEGIN
    DECLARE @sql NVARCHAR(400) = N'CREATE DATABASE [$(DbName)]';
    EXEC sp_executesql @sql;
END
GO

/* SQL Server Express は新しい DB を AUTO_CLOSE ON で作る。使っていない間に DB が閉じ、
   アプリを起動するたびに開き直して数秒遅れるので OFF にする（既にある DB にも効く） */
IF EXISTS (SELECT 1 FROM sys.databases WHERE name = N'$(DbName)' AND is_auto_close_on = 1)
    ALTER DATABASE [$(DbName)] SET AUTO_CLOSE OFF;
GO

USE [$(DbName)];
GO

SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO

/* ---------- drop (order matters) ---------- */
IF OBJECT_ID(N'dbo.v_architecture_summary', 'V') IS NOT NULL DROP VIEW dbo.v_architecture_summary;
IF OBJECT_ID(N'dbo.v_service_catalog', 'V')      IS NOT NULL DROP VIEW dbo.v_service_catalog;
GO
IF OBJECT_ID(N'dbo.t_architecture_export', 'U') IS NOT NULL DROP TABLE dbo.t_architecture_export;
IF OBJECT_ID(N'dbo.t_architecture_edge', 'U')   IS NOT NULL DROP TABLE dbo.t_architecture_edge;
IF OBJECT_ID(N'dbo.t_architecture_node', 'U')   IS NOT NULL DROP TABLE dbo.t_architecture_node;
IF OBJECT_ID(N'dbo.t_architecture', 'U')        IS NOT NULL DROP TABLE dbo.t_architecture;
IF OBJECT_ID(N'dbo.t_service_price', 'U')       IS NOT NULL DROP TABLE dbo.t_service_price;
IF OBJECT_ID(N'dbo.t_update_log', 'U')          IS NOT NULL DROP TABLE dbo.t_update_log;
IF OBJECT_ID(N'dbo.m_service', 'U')             IS NOT NULL DROP TABLE dbo.m_service;
IF OBJECT_ID(N'dbo.t_icon', 'U')                IS NOT NULL DROP TABLE dbo.t_icon;
IF OBJECT_ID(N'dbo.t_icon_package', 'U')        IS NOT NULL DROP TABLE dbo.t_icon_package;
IF OBJECT_ID(N'dbo.m_region', 'U')              IS NOT NULL DROP TABLE dbo.m_region;
IF OBJECT_ID(N'dbo.m_service_category', 'U')    IS NOT NULL DROP TABLE dbo.m_service_category;
IF OBJECT_ID(N'dbo.m_app_setting', 'U')         IS NOT NULL DROP TABLE dbo.m_app_setting;
GO

/* ---------- m_app_setting ---------- */
CREATE TABLE dbo.m_app_setting
(
    setting_key   NVARCHAR(80)  NOT NULL CONSTRAINT pk_m_app_setting PRIMARY KEY,
    setting_value NVARCHAR(400) NULL,
    remarks       NVARCHAR(200) NULL,
    updated_at    DATETIME2(0)  NOT NULL CONSTRAINT df_m_app_setting_upd DEFAULT SYSDATETIME()
);
GO

/* ---------- m_service_category ----------
   layer_no : layer index used by the automatic diagram layout
              0=Global/Edge 1=Network 2=Compute/App 3=Data
              4=Integration/AI 5=Security/Identity 6=Ops/Management
*/
CREATE TABLE dbo.m_service_category
(
    category_id   INT           NOT NULL IDENTITY(1,1) CONSTRAINT pk_m_service_category PRIMARY KEY,
    category_code NVARCHAR(60)  NOT NULL,
    category_name NVARCHAR(120) NOT NULL,
    icon_folder   NVARCHAR(120) NULL,
    layer_no      INT           NOT NULL CONSTRAINT df_m_service_category_layer DEFAULT 2,
    display_order INT           NOT NULL CONSTRAINT df_m_service_category_ord DEFAULT 100,
    is_active     BIT           NOT NULL CONSTRAINT df_m_service_category_act DEFAULT 1,
    CONSTRAINT uq_m_service_category_code UNIQUE (category_code),
    CONSTRAINT ck_m_service_category_layer CHECK (layer_no BETWEEN 0 AND 6)
);
GO

/* ---------- m_region ---------- */
CREATE TABLE dbo.m_region
(
    region_id       INT           NOT NULL IDENTITY(1,1) CONSTRAINT pk_m_region PRIMARY KEY,
    arm_region_name NVARCHAR(60)  NOT NULL,
    region_label    NVARCHAR(120) NOT NULL,
    geography       NVARCHAR(60)  NULL,
    display_order   INT           NOT NULL CONSTRAINT df_m_region_ord DEFAULT 100,
    is_active       BIT           NOT NULL CONSTRAINT df_m_region_act DEFAULT 1,
    CONSTRAINT uq_m_region_arm UNIQUE (arm_region_name)
);
GO

/* ---------- t_icon_package ---------- */
CREATE TABLE dbo.t_icon_package
(
    package_id    INT           NOT NULL IDENTITY(1,1) CONSTRAINT pk_t_icon_package PRIMARY KEY,
    version_tag   NVARCHAR(40)  NOT NULL,
    source_url    NVARCHAR(500) NOT NULL,
    file_size     BIGINT        NOT NULL CONSTRAINT df_t_icon_package_size DEFAULT 0,
    icon_count    INT           NOT NULL CONSTRAINT df_t_icon_package_cnt DEFAULT 0,
    extract_path  NVARCHAR(500) NULL,
    content_hash  NVARCHAR(64)  NULL,
    is_current    BIT           NOT NULL CONSTRAINT df_t_icon_package_cur DEFAULT 0,
    downloaded_at DATETIME2(0)  NOT NULL CONSTRAINT df_t_icon_package_dl DEFAULT SYSDATETIME()
);
GO

/* ---------- t_icon ---------- */
CREATE TABLE dbo.t_icon
(
    icon_id      INT            NOT NULL IDENTITY(1,1) CONSTRAINT pk_t_icon PRIMARY KEY,
    package_id   INT            NOT NULL,
    file_name    NVARCHAR(300)  NOT NULL,
    icon_folder  NVARCHAR(120)  NOT NULL CONSTRAINT df_t_icon_folder DEFAULT N'',
    icon_number  NVARCHAR(20)   NULL,
    icon_key     NVARCHAR(200)  NOT NULL,
    icon_title   NVARCHAR(200)  NOT NULL,
    svg_content  NVARCHAR(MAX)  NULL,
    file_path    NVARCHAR(500)  NULL,
    content_hash NVARCHAR(64)   NULL,
    created_at   DATETIME2(0)   NOT NULL CONSTRAINT df_t_icon_created DEFAULT SYSDATETIME(),
    CONSTRAINT fk_t_icon_package FOREIGN KEY (package_id)
        REFERENCES dbo.t_icon_package (package_id) ON DELETE CASCADE,
    CONSTRAINT uq_t_icon_pkg_file UNIQUE (package_id, icon_folder, file_name)
);
GO
CREATE INDEX ix_t_icon_key ON dbo.t_icon (icon_key) INCLUDE (package_id, icon_title);
GO

/* ---------- m_service ---------- */
CREATE TABLE dbo.m_service
(
    service_id      INT            NOT NULL IDENTITY(1,1) CONSTRAINT pk_m_service PRIMARY KEY,
    service_code    NVARCHAR(160)  NOT NULL,
    service_name    NVARCHAR(200)  NOT NULL,
    display_name_ja NVARCHAR(200)  NULL,
    category_id     INT            NOT NULL,
    service_family  NVARCHAR(100)  NULL,
    summary         NVARCHAR(400)  NULL,
    description     NVARCHAR(MAX)  NULL,
    doc_url         NVARCHAR(400)  NULL,
    icon_key        NVARCHAR(200)  NULL,
    icon_id         INT            NULL,
    default_sku     NVARCHAR(200)  NULL,
    default_unit    NVARCHAR(60)   NULL,
    default_monthly_units DECIMAL(18,4) NOT NULL CONSTRAINT df_m_service_units DEFAULT 1,
    is_seed         BIT            NOT NULL CONSTRAINT df_m_service_seed DEFAULT 0,
    is_active       BIT            NOT NULL CONSTRAINT df_m_service_act DEFAULT 1,
    created_at      DATETIME2(0)   NOT NULL CONSTRAINT df_m_service_created DEFAULT SYSDATETIME(),
    updated_at      DATETIME2(0)   NOT NULL CONSTRAINT df_m_service_updated DEFAULT SYSDATETIME(),
    CONSTRAINT uq_m_service_code UNIQUE (service_code),
    CONSTRAINT fk_m_service_category FOREIGN KEY (category_id)
        REFERENCES dbo.m_service_category (category_id),
    CONSTRAINT fk_m_service_icon FOREIGN KEY (icon_id)
        REFERENCES dbo.t_icon (icon_id)
);
GO
CREATE INDEX ix_m_service_name ON dbo.m_service (service_name);
CREATE INDEX ix_m_service_category ON dbo.m_service (category_id) INCLUDE (service_name, summary);
GO

/* ---------- t_service_price ---------- */
CREATE TABLE dbo.t_service_price
(
    price_id           BIGINT         NOT NULL IDENTITY(1,1) CONSTRAINT pk_t_service_price PRIMARY KEY,
    service_id         INT            NOT NULL,
    region_id          INT            NOT NULL,
    meter_id           NVARCHAR(60)   NOT NULL CONSTRAINT df_t_service_price_meter DEFAULT N'',
    meter_name         NVARCHAR(200)  NULL,
    sku_name           NVARCHAR(200)  NOT NULL CONSTRAINT df_t_service_price_sku DEFAULT N'',
    product_name       NVARCHAR(300)  NULL,
    arm_sku_name       NVARCHAR(200)  NULL,
    price_type         NVARCHAR(40)   NOT NULL CONSTRAINT df_t_service_price_type DEFAULT N'OnDemand',
    reservation_term   NVARCHAR(40)   NOT NULL CONSTRAINT df_t_service_price_term DEFAULT N'',
    unit_of_measure    NVARCHAR(60)   NULL,
    retail_price       DECIMAL(28,12) NOT NULL CONSTRAINT df_t_service_price_retail DEFAULT 0,
    unit_price         DECIMAL(28,12) NOT NULL CONSTRAINT df_t_service_price_unit DEFAULT 0,
    currency_code      NCHAR(3)       NOT NULL CONSTRAINT df_t_service_price_cur DEFAULT N'JPY',
    tier_minimum_units DECIMAL(28,12) NOT NULL CONSTRAINT df_t_service_price_tier DEFAULT 0,
    is_primary_region  BIT            NOT NULL CONSTRAINT df_t_service_price_prim DEFAULT 0,
    effective_start    DATETIME2(0)   NULL,
    source             NVARCHAR(30)   NOT NULL CONSTRAINT df_t_service_price_src DEFAULT N'seed',
    fetched_at         DATETIME2(0)   NOT NULL CONSTRAINT df_t_service_price_fetched DEFAULT SYSDATETIME(),
    CONSTRAINT fk_t_service_price_service FOREIGN KEY (service_id)
        REFERENCES dbo.m_service (service_id) ON DELETE CASCADE,
    CONSTRAINT fk_t_service_price_region FOREIGN KEY (region_id)
        REFERENCES dbo.m_region (region_id),
    CONSTRAINT uq_t_service_price UNIQUE
        (service_id, region_id, meter_id, sku_name, price_type, reservation_term, currency_code)
);
GO
CREATE INDEX ix_t_service_price_lookup
    ON dbo.t_service_price (service_id, region_id, currency_code, price_type)
    INCLUDE (retail_price, unit_of_measure, sku_name);
GO

/* ---------- t_update_log ---------- */
CREATE TABLE dbo.t_update_log
(
    log_id        BIGINT        NOT NULL IDENTITY(1,1) CONSTRAINT pk_t_update_log PRIMARY KEY,
    update_type   NVARCHAR(40)  NOT NULL,
    status        NVARCHAR(20)  NOT NULL,
    started_at    DATETIME2(0)  NOT NULL,
    finished_at   DATETIME2(0)  NULL,
    added_count   INT           NOT NULL CONSTRAINT df_t_update_log_add DEFAULT 0,
    updated_count INT           NOT NULL CONSTRAINT df_t_update_log_upd DEFAULT 0,
    skipped_count INT           NOT NULL CONSTRAINT df_t_update_log_skp DEFAULT 0,
    message       NVARCHAR(MAX) NULL
);
GO
CREATE INDEX ix_t_update_log_started ON dbo.t_update_log (started_at DESC);
GO

/* ---------- t_architecture ---------- */
CREATE TABLE dbo.t_architecture
(
    architecture_id   INT            NOT NULL IDENTITY(1,1) CONSTRAINT pk_t_architecture PRIMARY KEY,
    architecture_name NVARCHAR(200)  NOT NULL,
    description       NVARCHAR(MAX)  NULL,
    region_id         INT            NULL,
    currency_code     NCHAR(3)       NOT NULL CONSTRAINT df_t_architecture_cur DEFAULT N'JPY',
    base_currency_code NCHAR(3)      NOT NULL CONSTRAINT df_t_architecture_basecur DEFAULT N'USD',
    layout_mode       NVARCHAR(20)   NOT NULL CONSTRAINT df_t_architecture_layout DEFAULT N'layered',
    canvas_width      INT            NOT NULL CONSTRAINT df_t_architecture_w DEFAULT 1600,
    canvas_height     INT            NOT NULL CONSTRAINT df_t_architecture_h DEFAULT 1000,
    monthly_total     DECIMAL(19,2)  NOT NULL CONSTRAINT df_t_architecture_total DEFAULT 0,
    base_monthly_total DECIMAL(19,2) NOT NULL CONSTRAINT df_t_architecture_basetotal DEFAULT 0,
    created_by        NVARCHAR(100)  NULL,
    created_at        DATETIME2(0)   NOT NULL CONSTRAINT df_t_architecture_created DEFAULT SYSDATETIME(),
    updated_at        DATETIME2(0)   NOT NULL CONSTRAINT df_t_architecture_updated DEFAULT SYSDATETIME(),
    CONSTRAINT fk_t_architecture_region FOREIGN KEY (region_id) REFERENCES dbo.m_region (region_id)
);
GO

/* ---------- t_architecture_node ---------- */
CREATE TABLE dbo.t_architecture_node
(
    node_id         INT            NOT NULL IDENTITY(1,1) CONSTRAINT pk_t_architecture_node PRIMARY KEY,
    architecture_id INT            NOT NULL,
    service_id      INT            NOT NULL,
    node_label      NVARCHAR(200)  NOT NULL,
    layer_no        INT            NOT NULL CONSTRAINT df_t_arch_node_layer DEFAULT 2,
    seq_no          INT            NOT NULL CONSTRAINT df_t_arch_node_seq DEFAULT 0,
    pos_x           INT            NOT NULL CONSTRAINT df_t_arch_node_x DEFAULT 0,
    pos_y           INT            NOT NULL CONSTRAINT df_t_arch_node_y DEFAULT 0,
    width           INT            NOT NULL CONSTRAINT df_t_arch_node_w DEFAULT 190,
    height          INT            NOT NULL CONSTRAINT df_t_arch_node_h DEFAULT 120,
    quantity        DECIMAL(18,4)  NOT NULL CONSTRAINT df_t_arch_node_qty DEFAULT 1,
    monthly_units   DECIMAL(18,4)  NOT NULL CONSTRAINT df_t_arch_node_units DEFAULT 1,
    unit_price      DECIMAL(28,12) NOT NULL CONSTRAINT df_t_arch_node_price DEFAULT 0,
    base_unit_price DECIMAL(28,12) NOT NULL CONSTRAINT df_t_arch_node_baseprice DEFAULT 0,
    unit_of_measure NVARCHAR(60)   NULL,
    sku_name        NVARCHAR(200)  NULL,
    monthly_cost    DECIMAL(19,2)  NOT NULL CONSTRAINT df_t_arch_node_cost DEFAULT 0,
    base_monthly_cost DECIMAL(19,2) NOT NULL CONSTRAINT df_t_arch_node_basecost DEFAULT 0,
    icon_id         INT            NULL,
    note            NVARCHAR(400)  NULL,
    CONSTRAINT fk_t_arch_node_arch FOREIGN KEY (architecture_id)
        REFERENCES dbo.t_architecture (architecture_id) ON DELETE CASCADE,
    CONSTRAINT fk_t_arch_node_service FOREIGN KEY (service_id)
        REFERENCES dbo.m_service (service_id)
);
GO
CREATE INDEX ix_t_arch_node_arch ON dbo.t_architecture_node (architecture_id, layer_no, seq_no);
GO

/* ---------- t_architecture_edge ---------- */
CREATE TABLE dbo.t_architecture_edge
(
    edge_id         INT           NOT NULL IDENTITY(1,1) CONSTRAINT pk_t_architecture_edge PRIMARY KEY,
    architecture_id INT           NOT NULL,
    from_node_id    INT           NOT NULL,
    to_node_id      INT           NOT NULL,
    edge_label      NVARCHAR(120) NULL,
    edge_style      NVARCHAR(20)  NOT NULL CONSTRAINT df_t_arch_edge_style DEFAULT N'solid',
    CONSTRAINT fk_t_arch_edge_arch FOREIGN KEY (architecture_id)
        REFERENCES dbo.t_architecture (architecture_id) ON DELETE CASCADE,
    CONSTRAINT ck_t_arch_edge_style CHECK (edge_style IN (N'solid', N'dashed')),
    CONSTRAINT ck_t_arch_edge_self CHECK (from_node_id <> to_node_id)
);
GO
CREATE INDEX ix_t_arch_edge_arch ON dbo.t_architecture_edge (architecture_id);
GO

/* ---------- t_architecture_export ---------- */
CREATE TABLE dbo.t_architecture_export
(
    export_id       INT           NOT NULL IDENTITY(1,1) CONSTRAINT pk_t_architecture_export PRIMARY KEY,
    architecture_id INT           NOT NULL,
    export_format   NVARCHAR(10)  NOT NULL,
    file_path       NVARCHAR(500) NOT NULL,
    file_size       BIGINT        NOT NULL CONSTRAINT df_t_arch_export_size DEFAULT 0,
    exported_at     DATETIME2(0)  NOT NULL CONSTRAINT df_t_arch_export_at DEFAULT SYSDATETIME(),
    CONSTRAINT fk_t_arch_export_arch FOREIGN KEY (architecture_id)
        REFERENCES dbo.t_architecture (architecture_id) ON DELETE CASCADE,
    CONSTRAINT ck_t_arch_export_format CHECK (export_format IN (N'PNG', N'SVG', N'EMF'))
);
GO

/* ---------- views ---------- */
CREATE VIEW dbo.v_service_catalog
AS
SELECT  s.service_id,
        s.service_code,
        s.service_name,
        s.display_name_ja,
        s.summary,
        s.description,
        s.doc_url,
        s.icon_key,
        s.icon_id,
        s.default_sku,
        s.default_unit,
        s.default_monthly_units,
        s.service_family,
        s.is_seed,
        s.is_active,
        s.updated_at,
        c.category_id,
        c.category_code,
        c.category_name,
        c.layer_no,
        c.display_order AS category_order
FROM dbo.m_service AS s
INNER JOIN dbo.m_service_category AS c ON c.category_id = s.category_id;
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

PRINT N'schema created';
GO
