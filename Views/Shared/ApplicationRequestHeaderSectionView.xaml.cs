using System.Windows;
using System.Windows.Controls;

namespace DocMgr.Views.Shared;

/// <summary>
/// 建档申请与入网申请共用的「1. 申请信息」表头。
/// </summary>
public partial class ApplicationRequestHeaderSectionView : UserControl
{
    /// <summary>建档申请在表头中追加的身份字段（所属项目、库管模式等）。</summary>
    public static readonly DependencyProperty IdentityContentProperty = DependencyProperty.Register(
        nameof(IdentityContent),
        typeof(object),
        typeof(ApplicationRequestHeaderSectionView),
        new PropertyMetadata(null));

    /// <summary>建档申请把申请人、部门、日期显示为只读标签。</summary>
    public static readonly DependencyProperty ShowApplicantFieldsAsLabelsProperty = DependencyProperty.Register(
        nameof(ShowApplicantFieldsAsLabels),
        typeof(bool),
        typeof(ApplicationRequestHeaderSectionView),
        new PropertyMetadata(false));

    /// <summary>是否在表头底部显示证明材料行。建档申请改到所属项目行后关闭。</summary>
    public static readonly DependencyProperty ShowProofMaterialRowProperty = DependencyProperty.Register(
        nameof(ShowProofMaterialRow),
        typeof(bool),
        typeof(ApplicationRequestHeaderSectionView),
        new PropertyMetadata(true));

    public ApplicationRequestHeaderSectionView()
    {
        InitializeComponent();
    }

    /// <summary>宿主追加的表头内容。入网申请不使用。</summary>
    public object? IdentityContent
    {
        get => GetValue(IdentityContentProperty);
        set => SetValue(IdentityContentProperty, value);
    }

    /// <summary>申请人、部门、日期是否以标签显示。</summary>
    public bool ShowApplicantFieldsAsLabels
    {
        get => (bool)GetValue(ShowApplicantFieldsAsLabelsProperty);
        set => SetValue(ShowApplicantFieldsAsLabelsProperty, value);
    }

    /// <summary>是否显示表头底部的证明材料行。</summary>
    public bool ShowProofMaterialRow
    {
        get => (bool)GetValue(ShowProofMaterialRowProperty);
        set => SetValue(ShowProofMaterialRowProperty, value);
    }
}
