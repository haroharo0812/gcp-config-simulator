using System.ComponentModel;
using GcpConfigSim.Core.Models;

namespace GcpConfigSim.App.Forms;

/// <summary>サービス一覧 (機能 1) の 1 行。DataGridView へ直接バインドする。</summary>
public sealed class ServiceGridRow : INotifyPropertyChanged
{
    private bool _selected;

    public ServiceGridRow(ServiceCatalogRow source) => Source = source;

    public ServiceCatalogRow Source { get; }

    public GcpServiceItem Service => Source.Service;

    /// <summary>構成図に含めるかどうか。</summary>
    public bool Selected
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            _selected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Selected)));
        }
    }

    public int ServiceId => Service.ServiceId;
    public string ServiceName => Service.DisplayName;
    public string ApiName => Service.ServiceName;
    public string CategoryName => Service.CategoryName;
    public string LayerName => Core.Diagram.DiagramBuilder.LayerTitle(Service.LayerNo);

    /// <summary>機能概要。自動取り込みで概要が無いものはその旨を出す。</summary>
    public string Summary => string.IsNullOrWhiteSpace(Service.Summary)
        ? "(機能概要 未登録 — 詳細画面から入力できます)"
        : Service.Summary!;

    public decimal? UnitPrice => Source.RepresentativePrice;
    public string? UnitOfMeasure => Source.RepresentativeUnit;
    public string? SkuName => Source.RepresentativeSku;
    public decimal MonthlyUnits => Service.DefaultMonthlyUnits;
    public decimal? MonthlyCost => Source.EstimatedMonthlyCost;

    /// <summary>基準通貨 (USD) での単価と月額。Google Cloud の定価はこちらが基準。</summary>
    public decimal? BasePrice => Source.BasePrice;

    public decimal? BaseMonthlyCost => Source.EstimatedBaseMonthlyCost;
    public string BaseCurrencyCode => Source.BaseCurrencyCode;
    public bool ShowBaseCurrency => Source.ShowBaseCurrency;

    public int PriceCount => Source.PriceCount;
    public bool HasIcon => Service.IconId is not null;
    public string IconState => Service.IconId is not null ? "あり" : "なし";

    public event PropertyChangedEventHandler? PropertyChanged;
}
