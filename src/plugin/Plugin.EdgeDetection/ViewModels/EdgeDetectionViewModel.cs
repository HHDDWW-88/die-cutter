using CommunityToolkit.Mvvm.Input;
using Frame_Core.pluginParams;
using FrameCommunity.公共类;
using HalconDotNet;
using Plugin.EdgeDetection.Core;
using Plugin.EdgeDetection.Models;
using Plugin.EdgeDetection.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;



namespace Plugin.EdgeDetection.ViewModels
{
    /// <summary>
    /// 边缘检测界面 ViewModel。
    /// 重要约定：界面层的唯一参数源是 Frame_Core.pluginParams.ParamsEdgeDetection。
    /// EdgeDetectionParams 只作为算法层运行时 DTO 使用，不负责 XML 保存/读取。
    /// 图像统一使用 frameParams.ho_Image，界面层不释放该输入图像，避免释放上游流程仍在使用的 HObject。
    /// </summary>
    public partial class EdgeDetectionViewModel : BindableBase
    {
        private readonly IEdgeDetectionEngine engine;
        private ParamsEdgeDetection frameParams;
        private EdgeDetectionParams parameters;
        private HObject uiOwnedImage;
        private EdgeDetectionResult lastResult;
        private RoiParamViewModel selectedMaskRoi;
        private BlobRegionFeature selectedRegion;
        private FilterRuleParamViewModel selectedFilter;
        private string statusText = "等待加载图像";
        private string referenceSourceText = "未绑定";
        private string referenceStatusText = string.Empty;
        private string imageInfo = "图像大小: -";
        private string mouseInfo = "Row:- Col:- Gray:-";
        private string runSummary = "检测成功: -    区域数量: -    耗时: -";
        private double lastRightRow;
        private double lastRightCol;
        private bool hasRightPoint;
        private int activeLocalIndex = 1;

        public EdgeDetectionViewModel() : this(new EdgeDetectionEngine()) { }

        public EdgeDetectionViewModel(IEdgeDetectionEngine engine)
        {
            this.engine = engine;
            parameters = new EdgeDetectionParams();
            AddMaskRoiCommand = new RelayCommand(AddMaskRoi);
            DeleteMaskRoiCommand = new RelayCommand(DeleteSelectedMaskRoi, () => SelectedMaskRoi != null);
            AddFilterCommand = new RelayCommand(()=> AddFilterRequested?.Invoke());
            DeleteFilterCommand = new RelayCommand(DeleteSelectedFilter, () => SelectedFilter != null);
            ReloadCollections();
        }



        public ParamsEdgeDetection FrameParams { get { return frameParams; } }

        /// <summary>
        /// 当前图像统一从 ParamsEdgeDetection.ho_Image 取得。
        /// 不在 ViewModel 内维护第二份图像引用，也不在界面层 Dispose 输入图像。
        /// </summary>
        public HObject Image { get { return frameParams == null ? null : frameParams.ho_Image; } }

        public EdgeDetectionParams Parameters { get { return parameters; } }
        public ObservableCollection<RoiParamViewModel> MaskRois { get; } = new ObservableCollection<RoiParamViewModel>();
        public ObservableCollection<FilterRuleParamViewModel> Filters { get; } = new ObservableCollection<FilterRuleParamViewModel>();
        public ObservableCollection<BlobRegionFeature> Results { get; } = new ObservableCollection<BlobRegionFeature>();

        public IReadOnlyList<KeyValuePair<DetectRangeMode, string>> DetectModeItems { get; } = new List<KeyValuePair<DetectRangeMode, string>> { new KeyValuePair<DetectRangeMode, string>(DetectRangeMode.Global, "全局检测"), new KeyValuePair<DetectRangeMode, string>(DetectRangeMode.LocalRoi, "局部ROI检测") };
        public IReadOnlyList<KeyValuePair<RoiEditRole, string>> RoiRoleItems { get; } = new List<KeyValuePair<RoiEditRole, string>> { new KeyValuePair<RoiEditRole, string>(RoiEditRole.Local, "局部检测ROI"), new KeyValuePair<RoiEditRole, string>(RoiEditRole.Mask, "屏蔽ROI") };
        public IReadOnlyList<KeyValuePair<MorphMode, string>> MorphModeItems { get; } = new List<KeyValuePair<MorphMode, string>> { new KeyValuePair<MorphMode, string>(MorphMode.None, "不处理"), new KeyValuePair<MorphMode, string>(MorphMode.Open, "开运算"), new KeyValuePair<MorphMode, string>(MorphMode.Close, "闭运算"), new KeyValuePair<MorphMode, string>(MorphMode.FillUp, "填充孔洞"), new KeyValuePair<MorphMode, string>(MorphMode.OpenClose, "先开后闭"), new KeyValuePair<MorphMode, string>(MorphMode.CloseOpen, "先闭后开") };
        public IReadOnlyList<KeyValuePair<SortFeature, string>> SortFeatureItems { get; } = new List<KeyValuePair<SortFeature, string>> { new KeyValuePair<SortFeature, string>(SortFeature.Area, "面积"), new KeyValuePair<SortFeature, string>(SortFeature.Row, "中心Row"), new KeyValuePair<SortFeature, string>(SortFeature.Column, "中心Col") };
        public IReadOnlyList<KeyValuePair<SortDirection, string>> SortDirectionItems { get; } = new List<KeyValuePair<SortDirection, string>> { new KeyValuePair<SortDirection, string>(SortDirection.Asc, "升序"), new KeyValuePair<SortDirection, string>(SortDirection.Desc, "降序") };
        public IReadOnlyList<KeyValuePair<string, string>> FilterFeatureItems { get; } = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("area", "面积 area"), new KeyValuePair<string, string>("row", "质心Row row"), new KeyValuePair<string, string>("column", "质心Col column"), new KeyValuePair<string, string>("width", "宽度 width"), new KeyValuePair<string, string>("height", "高度 height"), new KeyValuePair<string, string>("circularity", "圆度 circularity"), new KeyValuePair<string, string>("rectangularity", "矩形度 rectangularity"), new KeyValuePair<string, string>("convexity", "凸性 convexity"), new KeyValuePair<string, string>("compactness", "紧凑度 compactness"), new KeyValuePair<string, string>("holes_num", "孔洞数 holes_num"), new KeyValuePair<string, string>("orientation", "方向 orientation"), new KeyValuePair<string, string>("ra", "长轴 ra"), new KeyValuePair<string, string>("rb", "短轴 rb"), new KeyValuePair<string, string>("anisometry", "长宽比 anisometry") };
        public IReadOnlyList<KeyValuePair<string, string>> FilterOperationItems { get; } = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("and", "并且 and"), new KeyValuePair<string, string>("or", "或者 or") };

        public RelayCommand AddMaskRoiCommand { get; set; }
        public RelayCommand DeleteMaskRoiCommand { get; set; }
        public RelayCommand AddFilterCommand { get; set; }
        public RelayCommand DeleteFilterCommand { get; set; }

        public RoiParamViewModel SelectedMaskRoi { get { return selectedMaskRoi; } set { SetProperty(ref selectedMaskRoi, value); DeleteMaskRoiCommand.NotifyCanExecuteChanged(); } }
        public BlobRegionFeature SelectedRegion { get { return selectedRegion; } set { SetProperty(ref selectedRegion, value); } }
        public FilterRuleParamViewModel SelectedFilter { get { return selectedFilter; } set { SetProperty(ref selectedFilter, value); DeleteFilterCommand.NotifyCanExecuteChanged(); } }
        public string StatusText { get { return statusText; } set { SetProperty(ref statusText, value); } }
        public string ReferenceSourceText { get { return referenceSourceText; } private set { SetProperty(ref referenceSourceText, value); } }
        public string ReferenceStatusText { get { return referenceStatusText; } private set { SetProperty(ref referenceStatusText, value); } }
        public string ImageInfo { get { return imageInfo; } set { SetProperty(ref imageInfo, value); } }
        public string MouseInfo { get { return mouseInfo; } set { SetProperty(ref mouseInfo, value); } }
        public string RunSummary { get { return runSummary; } set { SetProperty(ref runSummary, value); } }
        public EdgeDetectionResult LastResult { get { return lastResult; } }
        public Action AddFilterRequested { get; set; }

        public DetectRangeMode DetectMode { get { return parameters.DetectMode; } set { parameters.DetectMode = value; OnPropertyChanged(); } }
        public RoiEditRole EditRole { get { return parameters.EditRole; } set { parameters.EditRole = value; OnPropertyChanged(); } }

        public bool m_bIsEnable { get { return parameters.m_bIsEnable; } set { parameters.m_bIsEnable = value; OnPropertyChanged(); } }
        public bool EnableLocalRoi { get { return parameters.LocalRoi1.Enabled || parameters.LocalRoi2.Enabled; } set { parameters.LocalRoi1.Enabled = value; parameters.LocalRoi2.Enabled = value; OnPropertyChanged(); } }
        public bool EnableMaskRoi { get { return parameters.EnableMaskRoi; } set { parameters.EnableMaskRoi = value; OnPropertyChanged(); } }
        public bool ShowViewRoi { get { return parameters.ShowViewRoi; } set { parameters.ShowViewRoi = value; OnPropertyChanged(); } }
        public bool EnablePositionFollow { get { return parameters.EnablePositionFollow; } set { parameters.EnablePositionFollow = value; OnPropertyChanged(); } }
        public double ThresholdMin { get { return parameters.ThresholdMin; } set { parameters.ThresholdMin = value; OnPropertyChanged(); } }
        public double ThresholdMax { get { return parameters.ThresholdMax; } set { parameters.ThresholdMax = value; OnPropertyChanged(); } }
        public MorphMode MorphMode { get { return parameters.MorphMode; } set { parameters.MorphMode = value; OnPropertyChanged(); } }
        public double MorphRadius { get { return parameters.MorphRadius; } set { parameters.MorphRadius = value; OnPropertyChanged(); } }
        public SortFeature SortFeature { get { return parameters.SortFeature; } set { parameters.SortFeature = value; OnPropertyChanged(); } }
        public SortDirection SortDirection { get { return parameters.SortDirection; } set { parameters.SortDirection = value; OnPropertyChanged(); } }
        public double BaseRow { get { return parameters.BaseRow; } set { parameters.BaseRow = value; OnPropertyChanged(); } }
        public double BaseCol { get { return parameters.BaseCol; } set { parameters.BaseCol = value; OnPropertyChanged(); } }
        public double BaseAngle { get { return parameters.BaseAngle; } set { parameters.BaseAngle = value; OnPropertyChanged(); } }
        public double CurrentRow { get { return parameters.CurrentRow; } set { parameters.CurrentRow = value; OnPropertyChanged(); } }
        public double CurrentCol { get { return parameters.CurrentCol; } set { parameters.CurrentCol = value; OnPropertyChanged(); } }
        public double CurrentAngle { get { return parameters.CurrentAngle; } set { parameters.CurrentAngle = value; OnPropertyChanged(); } }
        public int ActiveLocalIndex
        {
            get { return activeLocalIndex; }
            set
            {
                activeLocalIndex = value == 2 ? 2 : 1;
                OnPropertyChanged();
                RaiseCurrentLocalRoi();
            }
        }
        public IReadOnlyList<KeyValuePair<int, string>> ActiveLocalIndexItems { get; } = new List<KeyValuePair<int, string>> { new KeyValuePair<int, string>(1, "检测区域 1"), new KeyValuePair<int, string>(2, "检测区域 2") };

        private RoiParam CurrentLocalRoi { get { return activeLocalIndex == 2 ? parameters.LocalRoi2 : parameters.LocalRoi1; } }

        public bool EnableLocalRoi1 { get { return parameters.LocalRoi1.Enabled; } set { parameters.LocalRoi1.Enabled = value; OnPropertyChanged(); OnPropertyChanged(nameof(EnableLocalRoi)); } }
        public bool EnableLocalRoi2 { get { return parameters.LocalRoi2.Enabled; } set { parameters.LocalRoi2.Enabled = value; OnPropertyChanged(); OnPropertyChanged(nameof(EnableLocalRoi)); } }

        // 区域1 坐标/偏移（界面直接绑定）
        public double Roi1Row1 { get { return parameters.LocalRoi1.Row1; } set { parameters.LocalRoi1.Row1 = value; OnPropertyChanged(); } }
        public double Roi1Col1 { get { return parameters.LocalRoi1.Col1; } set { parameters.LocalRoi1.Col1 = value; OnPropertyChanged(); } }
        public double Roi1Row2 { get { return parameters.LocalRoi1.Row2; } set { parameters.LocalRoi1.Row2 = value; OnPropertyChanged(); } }
        public double Roi1Col2 { get { return parameters.LocalRoi1.Col2; } set { parameters.LocalRoi1.Col2 = value; OnPropertyChanged(); } }
        public double Roi1TopOffsetRow { get { return parameters.LocalRoi1.TopOffsetRow; } set { parameters.LocalRoi1.TopOffsetRow = value; OnPropertyChanged(); } }
        public double Roi1BottomOffsetRow { get { return parameters.LocalRoi1.BottomOffsetRow; } set { parameters.LocalRoi1.BottomOffsetRow = value; OnPropertyChanged(); } }
        public double Roi1LeftOffsetCol { get { return parameters.LocalRoi1.LeftOffsetCol; } set { parameters.LocalRoi1.LeftOffsetCol = value; OnPropertyChanged(); } }
        public double Roi1RightOffsetCol { get { return parameters.LocalRoi1.RightOffsetCol; } set { parameters.LocalRoi1.RightOffsetCol = value; OnPropertyChanged(); } }

        // 区域2 坐标/偏移（界面直接绑定）
        public double Roi2Row1 { get { return parameters.LocalRoi2.Row1; } set { parameters.LocalRoi2.Row1 = value; OnPropertyChanged(); } }
        public double Roi2Col1 { get { return parameters.LocalRoi2.Col1; } set { parameters.LocalRoi2.Col1 = value; OnPropertyChanged(); } }
        public double Roi2Row2 { get { return parameters.LocalRoi2.Row2; } set { parameters.LocalRoi2.Row2 = value; OnPropertyChanged(); } }
        public double Roi2Col2 { get { return parameters.LocalRoi2.Col2; } set { parameters.LocalRoi2.Col2 = value; OnPropertyChanged(); } }
        public double Roi2TopOffsetRow { get { return parameters.LocalRoi2.TopOffsetRow; } set { parameters.LocalRoi2.TopOffsetRow = value; OnPropertyChanged(); } }
        public double Roi2BottomOffsetRow { get { return parameters.LocalRoi2.BottomOffsetRow; } set { parameters.LocalRoi2.BottomOffsetRow = value; OnPropertyChanged(); } }
        public double Roi2LeftOffsetCol { get { return parameters.LocalRoi2.LeftOffsetCol; } set { parameters.LocalRoi2.LeftOffsetCol = value; OnPropertyChanged(); } }
        public double Roi2RightOffsetCol { get { return parameters.LocalRoi2.RightOffsetCol; } set { parameters.LocalRoi2.RightOffsetCol = value; OnPropertyChanged(); } }

        // 画布当前激活 ROI 的转发属性（拖拽编辑与新增屏蔽 ROI 复用）
        public double LocalRow1 { get { return CurrentLocalRoi.Row1; } set { CurrentLocalRoi.Row1 = value; OnPropertyChanged(); } }
        public double LocalCol1 { get { return CurrentLocalRoi.Col1; } set { CurrentLocalRoi.Col1 = value; OnPropertyChanged(); } }
        public double LocalRow2 { get { return CurrentLocalRoi.Row2; } set { CurrentLocalRoi.Row2 = value; OnPropertyChanged(); } }
        public double LocalCol2 { get { return CurrentLocalRoi.Col2; } set { CurrentLocalRoi.Col2 = value; OnPropertyChanged(); } }
        public double TopOffsetRow { get { return CurrentLocalRoi.TopOffsetRow; } set { CurrentLocalRoi.TopOffsetRow = value; OnPropertyChanged(); } }
        public double BottomOffsetRow { get { return CurrentLocalRoi.BottomOffsetRow; } set { CurrentLocalRoi.BottomOffsetRow = value; OnPropertyChanged(); } }
        public double LeftOffsetCol { get { return CurrentLocalRoi.LeftOffsetCol; } set { CurrentLocalRoi.LeftOffsetCol = value; OnPropertyChanged(); } }
        public double RightOffsetCol { get { return CurrentLocalRoi.RightOffsetCol; } set { CurrentLocalRoi.RightOffsetCol = value; OnPropertyChanged(); } }

        private void RaiseCurrentLocalRoi()
        {
            OnPropertyChanged(nameof(LocalRow1)); OnPropertyChanged(nameof(LocalCol1));
            OnPropertyChanged(nameof(LocalRow2)); OnPropertyChanged(nameof(LocalCol2));
            OnPropertyChanged(nameof(TopOffsetRow)); OnPropertyChanged(nameof(BottomOffsetRow));
            OnPropertyChanged(nameof(LeftOffsetCol)); OnPropertyChanged(nameof(RightOffsetCol));
        }

        /// <summary>
        /// 绑定流程参数类。界面显示和保存都以 ParamsEdgeDetection 为准。
        /// </summary>
        public void BindFrameParams(ParamsEdgeDetection source)
        {
            frameParams = source;
            parameters = EdgeDetectionParamsMapper.ToRuntime(frameParams);
            UpdateImageInfo("流程输入图像");
            ReloadCollections();
            OnPropertyChanged(string.Empty);
           
        }

        public void clearMethod()
        {
            try
            {
                DetectModeItems.ToList().Clear();
                RoiRoleItems.ToList().Clear();
                MorphModeItems.ToList().Clear();
                SortFeatureItems.ToList().Clear();
                SortDirectionItems.ToList().Clear();
                FilterFeatureItems.ToList().Clear();
                FilterOperationItems.ToList().Clear();
                MaskRois.Clear();
                Filters.Clear();
                Results.Clear();
                AddMaskRoiCommand = null;
                DeleteMaskRoiCommand = null;
                AddFilterCommand = null; 



                 }
     
            catch (Exception)
            {

                //throw;
            }
        }

        /// <summary>
        /// 将界面修改回写到 ParamsEdgeDetection。保存和运行前必须调用。
        /// </summary>
        public void CommitToFrameParams()
        {
            if (frameParams == null) return;
            EdgeDetectionParamsMapper.ApplyToFrame(parameters, frameParams);
        }

        /// <summary>
        /// 加载测试图像到 ParamsEdgeDetection.ho_Image。
        /// 只释放界面自己加载并持有的上一张测试图；上游流程赋入的 ho_Image 生命周期不归界面管理。
        /// </summary>
        public void LoadImageToFrameParams(string path)
        {
            if (frameParams == null) return;
            HOperatorSet.ReadImage(out HObject image, path);
            HObject previousUiImage = uiOwnedImage;
            frameParams.ho_Image = image;
            uiOwnedImage = image;
            if (previousUiImage != null && !ReferenceEquals(previousUiImage, image) && previousUiImage.IsInitialized())
                previousUiImage.Dispose();
            UpdateImageInfo(Path.GetFileName(path));
            OnPropertyChanged(nameof(Image));
        }

        public void RunLocalOnly()
        {
            lastResult?.Dispose();
            CommitToFrameParams();
            lastResult = engine.Run(Image, parameters);
            Results.Clear();
            foreach (BlobRegionFeature item in lastResult.Regions) Results.Add(item);
            SelectedRegion = Results.Count > 0 ? Results[0] : null;
            RunSummary = string.Format(CultureInfo.InvariantCulture, "检测成功: {0}    区域数量: {1}    耗时: {2} ms", lastResult.Success, Results.Count, lastResult.ElapsedMs);
            StatusText = lastResult.Success ? "边缘检测完成" : "边缘检测失败: " + lastResult.Message;
            OnPropertyChanged(nameof(LastResult));
        }

        public void LoadResultsFromParams(ParamsEdgeDetection source)
        {
            Results.Clear();
            if (source != null && source.m_lOutRegionResults != null)
            {
                foreach (EdgeRegionResultParam item in source.m_lOutRegionResults)
                {
                    Results.Add(new BlobRegionFeature
                    {
                        Index = item.m_nIndex,
                        DefectKind = item.m_nDefectKind,
                        Area = item.m_fArea,
                        Row = item.m_fCenterRow,
                        Col = item.m_fCenterCol,
                        Rect2Row = item.m_fRect2Row,
                        Rect2Col = item.m_fRect2Col,
                        Ra = item.m_fRa,
                        Rb = item.m_fRb,
                        Ratio = item.m_fAspectRatio,
                        Phi = item.m_fPhi,
                        AngleDeg = item.m_fAngleDeg,
                        Circularity = item.m_fCircularity,
                        Rectangularity = item.m_fRectangularity,
                        MeanGray = item.m_fMeanGray,
                        DeviationGray = item.m_fDeviationGray,
                        MinGray = item.m_fMinGray,
                        MaxGray = item.m_fMaxGray,
                        Length1 = item.m_fLength1,
                        Length2 = item.m_fLength2
                    });
                }
            }
            SelectedRegion = Results.Count > 0 ? Results[0] : null;
            RunSummary = source == null ? "检测成功: -    区域数量: -    耗时: -" : string.Format(CultureInfo.InvariantCulture, "检测成功: {0}    区域数量: {1}    耗时: {2:0.###} ms", source.m_bRunSuccess, source.m_nRegionCount, source.m_fElapsedMs);
            StatusText = source == null ? "未执行" : source.m_strRunMessage;
            OnPropertyChanged(nameof(LastResult));
        }

        public void UpdateMouse(double row, double col, string gray)
        {
            MouseInfo = string.Format(CultureInfo.InvariantCulture, "Row:{0:0} Col:{1:0} Gray:{2}", row, col, gray);
        }

        public void SetLastRightPoint(double row, double col)
        {
            lastRightRow = row;
            lastRightCol = col;
            hasRightPoint = true;
            StatusText = string.Format(CultureInfo.InvariantCulture, "右键点 Row:{0:0.0} Col:{1:0.0}", row, col);
        }

        /// <summary>
        /// 释放界面私有资源：算法临时结果与界面自己加载的测试图。
        /// 上游流程传入的 frameParams.ho_Image 不在这里释放。
        /// </summary>
        public void ReleaseViewResources()
        {
            lastResult?.Dispose();
            lastResult = null;
            if (uiOwnedImage != null)
            {
                if (frameParams != null && ReferenceEquals(frameParams.ho_Image, uiOwnedImage))
                    frameParams.ho_Image = null;
                if (uiOwnedImage.IsInitialized())
                    uiOwnedImage.Dispose();
                uiOwnedImage = null;
            }
        }

        /// <summary>刷新位置跟随的基准点来源与状态（只读展示）。</summary>
        public void RefreshReferenceInfo(Frame_Core.IPlugin plugin)
        {
            string source = frameParams == null ? null : frameParams.m_strReferenceSourceModule;
            ReferenceSourceText = string.IsNullOrWhiteSpace(source) ? "未绑定（旧配置）" : source;

            Frame_Core.Process process = plugin == null ? null : Frame_Core.PluginHost.Context.GetProcessById(plugin.moduleInfo.ProcessID);
            ParamsFindIntersection sourceParams = null;
            if (process != null && !string.IsNullOrWhiteSpace(source))
            {
                sourceParams = process.GetModuleByName(source)?.PluginParams as ParamsFindIntersection;
            }

            if (string.IsNullOrWhiteSpace(source))
            {
                ReferenceStatusText = string.Empty;
            }
            else if (sourceParams == null)
            {
                ReferenceStatusText = "模块不存在";
            }
            else if (sourceParams.m_bUseReferencePoint)
            {
                ReferenceStatusText = string.Format("已记录 R={0:F2}  C={1:F2}", sourceParams.m_fReferenceRow, sourceParams.m_fReferenceCol);
            }
            else
            {
                ReferenceStatusText = "未记录";
            }
        }

        private void AddMaskRoi()
        {
            int index = MaskRois.Count + 1;
            RoiParam roi = new RoiParam { Index = index, Enabled = true, Name = "屏蔽ROI-" + index, Shape = RoiShapeType.Rectangle1, Row1 = LocalRow1, Col1 = LocalCol1, Row2 = LocalRow1 + 200, Col2 = LocalCol1 + 300, CenterRow = LocalRow1 + 100, CenterCol = LocalCol1 + 150, Length1 = 150, Length2 = 100, Radius = 80 };
            parameters.MaskRois.Add(roi);
            RoiParamViewModel item = new RoiParamViewModel(roi);
            MaskRois.Add(item);
            SelectedMaskRoi = item;
            EditRole = RoiEditRole.Mask;
        }

        private void DeleteSelectedMaskRoi()
        {
            if (SelectedMaskRoi == null) return;
            parameters.MaskRois.Remove(SelectedMaskRoi.Model);
            MaskRois.Remove(SelectedMaskRoi);
            for (int i = 0; i < MaskRois.Count; i++)
            {
                MaskRois[i].Index = i + 1;
                MaskRois[i].Name = "屏蔽ROI-" + (i + 1).ToString(CultureInfo.InvariantCulture);
            }
            SelectedMaskRoi = MaskRois.Count > 0 ? MaskRois[0] : null;
        }

        public void AddFilter(FilterRuleParam rule)
        {
            if (rule == null) return;
            parameters.Filters.Add(rule);
            FilterRuleParamViewModel item = new FilterRuleParamViewModel(rule);
            Filters.Add(item);
            SelectedFilter = item;
        }

        private void DeleteSelectedFilter()
        {
            if (SelectedFilter == null) return;
            parameters.Filters.Remove(SelectedFilter.Model);
            Filters.Remove(SelectedFilter);
            SelectedFilter = Filters.Count > 0 ? Filters[0] : null;
        }

        private void ReloadCollections()
        {
            MaskRois.Clear();
            if (parameters.MaskRois != null)
            {
                foreach (RoiParam roi in parameters.MaskRois) MaskRois.Add(new RoiParamViewModel(roi));
            }
            Filters.Clear();
            if (parameters.Filters != null)
            {
                foreach (FilterRuleParam filter in parameters.Filters) Filters.Add(new FilterRuleParamViewModel(filter));
            }
            SelectedMaskRoi = MaskRois.Count > 0 ? MaskRois[0] : null;
            SelectedFilter = Filters.Count > 0 ? Filters[0] : null;
        }

        private void UpdateImageInfo(string name)
        {
            if (Image != null && Image.IsInitialized())
            {
                HOperatorSet.GetImageSize(Image, out HTuple width, out HTuple height);
                ImageInfo = string.Format(CultureInfo.InvariantCulture, "图像大小: {0} x {1}", width.I, height.I);
                StatusText = "图像已绑定: " + name;
            }
            else
            {
                ImageInfo = "图像大小: -";
            }
        }
    }
}
