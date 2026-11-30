using System.ComponentModel;
using System.ComponentModel.DataAnnotations.Schema;
using System.Runtime.CompilerServices;
using DocMgr.Models.NetworkTransfer;
using DocMgr.Models.Shared;
using DocMgr.Services.YearlyArchive;

namespace DocMgr.Models.YearlyArchive
{
    // 年度资料【登记】申请记录表
    public class YearlyArchiveRegisterRecord : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        private void NotifyPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        public const int Unsubmitted = ApplicationWorkflowStatus.Draft;
        public const int Submitted = ApplicationWorkflowStatus.Submitted;
        public const int Approved = ApplicationWorkflowStatus.Approved;
        public const int SignedUploaded = ApplicationWorkflowStatus.SignedUploaded;
        public const int Completed = ApplicationWorkflowStatus.Completed;
        public const int WithdrawnVoid = ApplicationWorkflowStatus.Withdrawn;
        public const int ForceVoided = ApplicationWorkflowStatus.ForceWithdrawn;
        public const int Draft = Unsubmitted;
        public const int ApprovedReceived = Approved;
        public const int Archived = Completed;
        public const int TrackPending = 0;
        public const int TrackArchived = 1;

        /// <summary>
        /// 主键
        /// </summary>
        public int Id { get; set; }

        /// <summary>
        /// 申请单编号
        /// </summary>
        public string FormNo { get; set; } = string.Empty;

        /// <summary>来源出网申请单 Id；非出网转入草稿时为空。</summary>
        public int? SourceNetworkOutboundRecordId { get; set; }

        /// <summary>来源出网申请单编号快照。</summary>
        public string SourceNetworkOutboundNo { get; set; } = string.Empty;

        /// <summary>跨域业务链 Id；用于从建档申请反查来源出网业务。</summary>
        public int? BusinessChainId { get; set; }

        public NetworkArchiveBusinessChain? BusinessChain { get; set; }

        /// <summary>
        /// 状态
        /// </summary>
        public int Status { get; set; } = Unsubmitted;

        /// <summary>
        /// 创建时间
        /// </summary>
        public DateTime CreatedDate { get; set; }

        /// <summary>
        /// 归档时间
        /// </summary>
        public DateTime? ArchivedDate { get; set; }

        /// <summary>
        /// 模拟介质立档状态
        /// </summary>
        public int SimulatedArchiveStatus { get; set; } = TrackPending;

        /// <summary>
        /// 电子介质立档状态
        /// </summary>
        public int ElectronicArchiveStatus { get; set; } = TrackPending;

        /// <summary>
        /// 归档盒集合（由介质明细的 ArchiveBoxLinks 推导，不再落库存储）。
        /// </summary>
        [NotMapped]
        public List<YearlyArchiveBox> ArchiveBoxes => ArchiveContainerRegisterRecordProjectionSupport.ProjectRecordArchiveBoxes(this);

        /// <summary>
        /// 电子介质立档单元集合（由介质明细的电子立档链接推导，不再落库存储）。
        /// </summary>
        [NotMapped]
        public List<YearlyElectronicArchiveUnit> ElectronicArchiveUnits => ArchiveContainerRegisterRecordProjectionSupport.ProjectRecordElectronicUnits(this);

        [NotMapped]
        public string ArchiveBoxNos
        {
            get
            {
                return JoinDisplayValues(
                    ArchiveBoxes.Select(b => b.ArchiveSequenceNo)
                        .Concat(ElectronicArchiveUnits.Select(unit => unit.ElectronicArchiveNo)));
            }
        }

        [NotMapped]
        public string ArchiveBoxLocations
        {
            get
            {
                return JoinDisplayValues(
                    ArchiveBoxes.Select(b => b.BoxLocationCode)
                        .Concat(ElectronicArchiveUnits.Select(unit => unit.StorageLocation)));
            }
        }

        private static string JoinDisplayValues(IEnumerable<string?> values)
        {
            var items = values
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Select(value => value!.Trim())
                .Distinct()
                .ToList();

            return items.Count == 0 ? "-" : string.Join("; ", items);
        }

        /// <summary>
        /// 所属项目Id
        /// </summary>
        public int? ProjectId { get; set; }

        /// <summary>
        /// 所属项目
        /// </summary>
        public string? ProjectName
        {
            get => _projectName;
            set
            {
                if (string.Equals(_projectName, value, StringComparison.Ordinal))
                {
                    return;
                }

                _projectName = value;
                NotifyPropertyChanged();
            }
        }

        private string? _projectName;

        private string _implementYear = string.Empty;

        /// <summary>
        /// 所属项目实施年度。列表展示用，不入库；由 <see cref="RegisterRecordImplementYearSupport"/> 按 <see cref="ProjectId"/> 填入。
        /// </summary>
        [NotMapped]
        public string ImplementYear
        {
            get => _implementYear;
            set
            {
                string year = value?.Trim() ?? string.Empty;
                if (string.Equals(_implementYear, year, StringComparison.Ordinal))
                {
                    return;
                }

                _implementYear = year;
                NotifyPropertyChanged();
            }
        }

        /// <summary>
        /// 资料名称
        /// </summary>
        public string MaterialName
        {
            get => _materialName;
            set
            {
                string v = value ?? string.Empty;
                if (string.Equals(_materialName, v, StringComparison.Ordinal))
                {
                    return;
                }

                _materialName = v;
                NotifyPropertyChanged();
            }
        }

        private string _materialName = string.Empty;

        /// <summary>
        /// 存档目的
        /// </summary>
        public string ArchivePurpose
        {
            get => _archivePurpose;
            set
            {
                string v = value ?? string.Empty;
                if (string.Equals(_archivePurpose, v, StringComparison.Ordinal))
                {
                    return;
                }

                _archivePurpose = v;
                NotifyPropertyChanged();
            }
        }

        private string _archivePurpose = string.Empty;

        /// <summary>
        /// 库管模式为「其他」时的补充说明。
        /// </summary>
        public string ArchivePurposeNote
        {
            get => _archivePurposeNote;
            set
            {
                string v = value ?? string.Empty;
                if (string.Equals(_archivePurposeNote, v, StringComparison.Ordinal))
                {
                    return;
                }

                _archivePurposeNote = v;
                NotifyPropertyChanged();
            }
        }

        private string _archivePurposeNote = string.Empty;

        /// <summary>
        /// 证明材料备注（「无」表示未附证明材料；有材料时填写名称）。
        /// </summary>
        public string ProofMaterialNote
        {
            get => _proofMaterialNote;
            set
            {
                string v = value ?? string.Empty;
                if (string.Equals(_proofMaterialNote, v, StringComparison.Ordinal))
                {
                    return;
                }

                _proofMaterialNote = v;
                NotifyPropertyChanged();
            }
        }

        private string _proofMaterialNote = ArchiveRegisterDomainValues.ProofMaterialNoneText;

        /// <summary>
        /// 其他要求
        /// </summary>
        public string OtherRequests
        {
            get => _otherRequests;
            set
            {
                string v = value ?? string.Empty;
                if (string.Equals(_otherRequests, v, StringComparison.Ordinal))
                {
                    return;
                }

                _otherRequests = v;
                NotifyPropertyChanged();
            }
        }

        private string _otherRequests = string.Empty;

        /// <summary>
        /// 申请说明。提交时必填。
        /// </summary>
        public string Reason
        {
            get => _reason;
            set
            {
                string v = value ?? string.Empty;
                if (string.Equals(_reason, v, StringComparison.Ordinal))
                {
                    return;
                }

                _reason = v;
                NotifyPropertyChanged();
            }
        }

        private string _reason = string.Empty;

        /// <summary>
        /// 申请人用户ID（草稿待办归属）。
        /// </summary>
        public int ApplicantUserId { get; set; }

        /// <summary>
        /// 申请人
        /// </summary>
        public string ApplicantName
        {
            get => _applicantName;
            set
            {
                string v = value ?? string.Empty;
                if (string.Equals(_applicantName, v, StringComparison.Ordinal))
                {
                    return;
                }

                _applicantName = v;
                NotifyPropertyChanged();
            }
        }

        private string _applicantName = string.Empty;

        /// <summary>
        /// 申请部门
        /// </summary>
        public string ApplicantDept
        {
            get => _applicantDept;
            set
            {
                string v = value ?? string.Empty;
                if (string.Equals(_applicantDept, v, StringComparison.Ordinal))
                {
                    return;
                }

                _applicantDept = v;
                NotifyPropertyChanged();
            }
        }

        private string _applicantDept = string.Empty;

        /// <summary>
        /// 申请日期
        /// </summary>
        public DateTime ApplicantDate
        {
            get => _applicantDate;
            set
            {
                if (_applicantDate == value)
                {
                    return;
                }

                _applicantDate = value;
                NotifyPropertyChanged();
            }
        }

        private DateTime _applicantDate;

        /// <summary>
        /// 生产管理科意见
        /// </summary>
        public string ProdDeptOpinion { get; set; } = string.Empty;

        /// <summary>
        /// 生产科签字。
        /// </summary>
        public string ProductionHead { get; set; } = string.Empty;

        /// <summary>
        /// 生产科签字日期。
        /// </summary>
        public DateTime? ProductionHeadDate { get; set; }

        /// <summary>
        /// 科研开发室意见（历史栏位名；签字位已迁至 ArchiveRoomHead）。
        /// </summary>
        public string RndDeptOpinion { get; set; } = string.Empty;

        /// <summary>
        /// 资料室签字。
        /// </summary>
        public string ArchiveRoomHead { get; set; } = string.Empty;

        /// <summary>
        /// 资料室签字日期。
        /// </summary>
        public DateTime? ArchiveRoomHeadDate { get; set; }

        /// <summary>
        /// 分管领导意见（院级）。
        /// </summary>
        public string DeputyOpinion { get; set; } = string.Empty;

        /// <summary>
        /// 分管资料院长签字。
        /// </summary>
        public string ArchiveDeputyPresident { get; set; } = string.Empty;

        /// <summary>
        /// 分管资料院长签字日期。
        /// </summary>
        public DateTime? ArchiveDeputyPresidentDate { get; set; }

        /// <summary>
        /// 分管生产院长签字。
        /// </summary>
        public string ProductionVicePresident { get; set; } = string.Empty;

        /// <summary>
        /// 分管生产院长签字日期。
        /// </summary>
        public DateTime? ProductionVicePresidentDate { get; set; }

        /// <summary>
        /// 移交人
        /// </summary>
        public string Deliverer { get; set; } = string.Empty;

        /// <summary>
        /// 移交日期
        /// </summary>
        public DateTime? DeliverDate { get; set; }

        /// <summary>
        /// 资料管理员
        /// </summary>
        public string Administrator { get; set; } = string.Empty;

        /// <summary>
        /// 接收日期
        /// </summary>
        public DateTime? AdminDate { get; set; }

        /// <summary>
        /// 部门审核签字。
        /// </summary>
        public string DeptHead { get; set; } = string.Empty;

        /// <summary>
        /// 部门审核日期。
        /// </summary>
        public DateTime? DeptHeadDate { get; set; }

        /// <summary>
        /// 打印次数（交接单/审批单累计）。
        /// </summary>
        public int PrintCount { get; set; }

        /// <summary>
        /// 最后打印时间。
        /// </summary>
        public DateTime? LastPrintedAt { get; set; }

        /// <summary>
        /// 首次打印时间。
        /// </summary>
        public DateTime? FirstPrintedAt { get; set; }

        [NotMapped]
        public bool IsDraft => Status == Unsubmitted;

        [NotMapped]
        public bool IsSubmitted => Status == Submitted;

        [NotMapped]
        public bool IsApprovedReceived => Status == Approved;

        [NotMapped]
        public bool IsSignedUploaded => Status == SignedUploaded;

        [NotMapped]
        public bool IsArchived => Status == Completed;

        [NotMapped]
        public bool IsWithdrawnVoid => Status == WithdrawnVoid;

        [NotMapped]
        public bool IsForceVoided => Status == ForceVoided;

        [NotMapped]
        public bool HasElectronicMedia => MediaEntries.Any(m => string.Equals(m.MediaKind, ArchiveRegisterDomainValues.MediaKindElectronic, StringComparison.Ordinal));

        [NotMapped]
        public bool HasSimulatedMedia => MediaEntries.Any(m => string.Equals(m.MediaKind, ArchiveRegisterDomainValues.MediaKindSimulated, StringComparison.Ordinal));

        [NotMapped]
        public bool IsElectronicArchived => !HasElectronicMedia || ElectronicArchiveStatus == TrackArchived;

        [NotMapped]
        public bool IsSimulatedArchived => !HasSimulatedMedia || SimulatedArchiveStatus == TrackArchived;

        [NotMapped]
        public bool IsApprovedOrArchived => IsApprovedReceived || IsSignedUploaded || IsArchived;

        [NotMapped]
        public bool HasApprovalInput =>
            !string.IsNullOrWhiteSpace(ProdDeptOpinion)
            || !string.IsNullOrWhiteSpace(ProductionHead)
            || ProductionHeadDate.HasValue
            || !string.IsNullOrWhiteSpace(RndDeptOpinion)
            || !string.IsNullOrWhiteSpace(ArchiveRoomHead)
            || ArchiveRoomHeadDate.HasValue
            || !string.IsNullOrWhiteSpace(DeputyOpinion)
            || !string.IsNullOrWhiteSpace(ArchiveDeputyPresident)
            || ArchiveDeputyPresidentDate.HasValue
            || !string.IsNullOrWhiteSpace(ProductionVicePresident)
            || ProductionVicePresidentDate.HasValue
            || !string.IsNullOrWhiteSpace(Deliverer)
            || DeliverDate.HasValue
            || !string.IsNullOrWhiteSpace(Administrator)
            || AdminDate.HasValue
            || !string.IsNullOrWhiteSpace(DeptHead)
            || DeptHeadDate.HasValue;

        [NotMapped]
        /// <summary>申请人仅草稿可改删申请内容；已提交后须撤回作废再新建。</summary>
        public bool CanApplicantModifyOrDelete => IsDraft;

        [NotMapped]
        public bool CanCancelRegister => Id > 0 && (IsDraft || IsSubmitted) && !HasApprovalInput;

        [NotMapped]
        public bool CanForceCleanupRegister => CanCancelRegister;

        public void MarkAsDraft() => Status = Draft;

        public void MarkAsSubmitted() => Status = Submitted;

        public void MarkAsApprovedReceived() => Status = Approved;

        public void MarkAsSignedUploaded() => Status = SignedUploaded;

        public void MarkAsCompleted() => Status = Completed;

        public void MarkAsWithdrawnVoid() => Status = WithdrawnVoid;

        public void MarkAsForceVoided() => Status = ForceVoided;

        public void MarkSimulatedAsArchived()
        {
            SimulatedArchiveStatus = TrackArchived;
            RefreshOverallArchiveStatus();
        }

        public void MarkElectronicAsArchived()
        {
            ElectronicArchiveStatus = TrackArchived;
            RefreshOverallArchiveStatus();
        }

        public void RefreshOverallArchiveStatus()
        {
            ArchivedDate = IsElectronicArchived && IsSimulatedArchived
                ? (ArchivedDate ?? DateTime.Now)
                : null;
        }

        [NotMapped]
        public string StatusStr => ApplicationWorkflowStatus.ToDisplay(Status);

        [NotMapped]
        public string StatusColor => ApplicationWorkflowStatusDisplayColorSupport.ResolveForeground(Status);

        /// <summary>
        /// 资料立档进度摘要（模拟介质 + 电子介质）。
        /// </summary>
        [NotMapped]
        public string FilingStatusStr
        {
            get
            {
                bool hasSimulated = HasSimulatedMedia;
                bool hasElectronic = HasElectronicMedia;

                if (!hasSimulated && !hasElectronic)
                {
                    return "无需立档";
                }

                bool simulatedDone = !hasSimulated || SimulatedArchiveStatus == TrackArchived;
                bool electronicDone = !hasElectronic || ElectronicArchiveStatus == TrackArchived;

                if (simulatedDone && electronicDone)
                {
                    return "已全部立档";
                }

                bool simulatedStarted = hasSimulated
                    && (SimulatedArchiveStatus == TrackArchived || ArchiveBoxes.Count > 0);
                bool electronicStarted = hasElectronic
                    && (ElectronicArchiveStatus == TrackArchived || ElectronicArchiveUnits.Count > 0);

                if (!simulatedStarted && !electronicStarted)
                {
                    return "未立档";
                }

                return "部分立档";
            }
        }

        /// <summary>
        /// 介质明细
        /// </summary>
        public virtual List<YearlyArchiveRegisterMedia> MediaEntries { get; set; } = new List<YearlyArchiveRegisterMedia>();
    }
}