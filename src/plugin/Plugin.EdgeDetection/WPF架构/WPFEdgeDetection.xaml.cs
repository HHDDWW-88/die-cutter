using Frame_Core;
using Frame_Core.pluginParams;
using FrameCommunity.公共类;
using HalconDotNet;
using Plugin.EdgeDetection.Core;
using Plugin.EdgeDetection.Models;
using Plugin.EdgeDetection.Services;
using Plugin.EdgeDetection.ViewModels;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Forms;
using System.Windows.Media;


namespace Plugin.EdgeDetection.WPFArchitecture
{
    public partial class WPFEdgeDetection : System.Windows.Controls.UserControl, IPluginWpfView
    {
        // WPF 页面只绑定 ViewModel；ViewModel 内部的参数源必须来自 ParamsEdgeDetection。
        // EdgeDetectionParams 只作为算法运行时 DTO，不能作为界面保存/读取对象。
        private EdgeDetectionViewModel vm = new EdgeDetectionViewModel();
        private HalconViewRoiAdapter mainDisplay;
        private HalconViewRoiAdapter previewDisplay;
        private HalconViewRoiAdapter resultDisplay;
        private HWindowControl mainHalcon;
        private HWindowControl previewHalcon;
        private HWindowControl resultHalcon;
        private HObject selectedRegion;
        private bool switchingRoi;
        private bool viewDisposed;
        private bool localRunAwaitingCallback;

        public EdgeDetectionObj PluginObject { get; private set; }
        public PluginParamsBase PluginParams { get; private set; }
        IPlugin IPluginWpfView.PluginObject { get { return PluginObject; } }
        PluginParamsBase IPluginWpfView.PluginParams { get { return PluginParams; } }
   
        public WPFEdgeDetection()
        {
            // 令牌字典必须挂在控件自身：本应用没有 WPF Application 对象，缺这一步 DynamicResource 会静默回退。
            Frame_UI.Wpf.ThemeScope.Ensure(this);
            InitializeComponent();
       
            DataContext = vm;
            vm.PropertyChanged += OnViewModelPropertyChanged;
            vm.AddFilterRequested = ShowAddFilterDialog;
        }


       
        public void BindPlugin(IPlugin plugin)
        {
            // 宿主 WPFFormPluginBase 打开页面时调用。
            // 这里把插件对象和 ParamsEdgeDetection 传给界面层，后续所有界面读写都围绕这个参数类。
            PluginObject = plugin as EdgeDetectionObj;
            PluginParams = PluginObject == null ? null : PluginObject.PluginParams;
            ParamsEdgeDetection p = PluginParams as ParamsEdgeDetection;
            if (p == null) return;

            vm.BindFrameParams(p);
            vm.RefreshReferenceInfo(PluginObject);
            ShowFrameImage(true);
        }

        public void RefreshBindings()
        {
            DataContext = null;
            DataContext = vm;
        }

        public PluginViewActionResult RunFromHost()
        {
            
            // 所有执行入口都必须汇总到 RunFromHost：
            // 1. WPFFormPluginBase 底部“执行”按钮会调用这里。
            // 2. 插件页面内部“执行”按钮也调用这里。
            // 这样参数提交、算法执行、界面刷新、外层通知只维护一份逻辑。
            Stopwatch watch = Stopwatch.StartNew();
            bool success = false;
            PluginViewActionResult actionResult = null;
            try
            {
                BeforeRun();
                if (PluginObject != null && PluginParams is ParamsEdgeDetection)
                {
                    // 页面内部执行会同步触发宿主回调（Dispatcher 异步进入），这里标记后由回调跳过重复刷新
                    localRunAwaitingCallback = true;
                    success = PluginObject.ExecuteObj();
                }
                else
                {
                    success = PluginObject != null ? PluginObject.ExecuteObj() : RunLocalOnly();
                }
                watch.Stop();
                actionResult = BuildRunResult(success, watch.ElapsedMilliseconds);
            }
            catch (Exception ex)
            {
                if (watch.IsRunning) watch.Stop();
                localRunAwaitingCallback = false;
                ParamsEdgeDetection p = PluginParams as ParamsEdgeDetection;
                if (p != null)
                {
                    p.m_bRunSuccess = false;
                    p.m_bIsFind = false;
                    p.m_strRunMessage = ex.Message;
                }
                actionResult = PluginViewActionResult.Fail("边缘检测异常：" + ex.Message, watch.ElapsedMilliseconds);
            }
            finally
            {
                if (watch.IsRunning) watch.Stop();
                AfterRun(success, watch.ElapsedMilliseconds);
            }

            return actionResult;
        }

        public PluginViewActionResult SaveFromHost(string filePath)
        {
            Stopwatch watch = Stopwatch.StartNew();
            bool success = false;
            PluginViewActionResult actionResult = null;
            try
            {
                BeforeSave();
                if (PluginObject != null)
                {
                    PluginObject.moduleInfo.filePath = filePath;
                    if (PluginObject.PluginParams != null) PluginObject.PluginParams.filePath = filePath;
                    success = PluginObject.saveParams();
                }
                else if (PluginParams != null)
                {
                    PluginParams.filePath = filePath;
                    success = PluginParams.Save();
                }

                watch.Stop();
                actionResult = success ? PluginViewActionResult.Ok("参数已保存", watch.ElapsedMilliseconds) : PluginViewActionResult.Fail("参数保存失败", watch.ElapsedMilliseconds);
            }
            catch (Exception ex)
            {
                if (watch.IsRunning) watch.Stop();
                actionResult = PluginViewActionResult.Fail("参数保存异常：" + ex.Message, watch.ElapsedMilliseconds);
            }
            finally
            {
                if (watch.IsRunning) watch.Stop();
                AfterSave(success);
            }

            return actionResult;
        }

        public void CloseFromHost()
        {
            // 关闭只提交界面当前值并释放界面局部资源，不写 XML，避免关闭窗口时悄悄覆盖参数文件。
            BeforeSave();
            DisposeView();
        }

        private PluginViewActionResult BuildRunResult(bool success, long elapsedMs)
        {
            ParamsEdgeDetection p = PluginParams as ParamsEdgeDetection;
            if (p == null) return PluginViewActionResult.Fail("参数对象为空", elapsedMs);

            string message = success ? "边缘检测完成" : "边缘检测失败：" + p.m_strRunMessage;
            return new PluginViewActionResult { Success = success, Message = message, ElapsedMs = elapsedMs };
        }

        public void BeforeRun()
        {
            // 运行前提交界面绑定和当前 ViewROI 参数，再回写到 ParamsEdgeDetection。
            CommitBindings();
            SaveCurrentViewRoi();
            ParamsEdgeDetection p = PluginParams as ParamsEdgeDetection;
            if (p == null) return;
            vm.CommitToFrameParams();
        }

        public void AfterRun(bool success, long elapsedMs)
        {
            ParamsEdgeDetection p = PluginParams as ParamsEdgeDetection;
            if (p != null)
            {
                vm.LoadResultsFromParams(p);
                vm.StatusText = success ? "EdgeDetection OK" : "EdgeDetection failed: " + p.m_strRunMessage;
                vm.RunSummary = string.Format(CultureInfo.InvariantCulture, "Success: {0}    Region count: {1}    Cost: {2:0.###} ms", p.m_bRunSuccess, p.m_nRegionCount, p.m_fElapsedMs);
            }
            ShowFrameImage(false);
            UpdateSelectedRegion();
            mainDisplay?.Repaint();
            previewDisplay?.Repaint();
            resultDisplay?.Repaint();
            RefreshBindings();
        }

        public void BeforeSave()
        {
            // 保存前只回写 ParamsEdgeDetection，实际保存由 PluginObject.saveParams()/PluginParams.Save() 完成。
            CommitBindings();
            SaveCurrentViewRoi();
            vm.CommitToFrameParams();
        }

        public void AfterSave(bool success)
        {
            vm.StatusText = success ? "Save params OK" : "Save params failed";
            RefreshBindings();
        }

        public void BeforeClose()
        {
            BeforeSave();
            DisposeView();
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            InitHalconViews();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            //DisposeView();
        }

        private void InitHalconViews()
        {
            if (mainDisplay != null) return;
            mainHalcon = CreateHalconControl();
            previewHalcon = CreateHalconControl();
            resultHalcon = CreateHalconControl();
            MainHost.Child = mainHalcon;
            PreviewHost.Child = previewHalcon;
            ResultHost.Child = resultHalcon;
            mainDisplay = new HalconViewRoiAdapter(mainHalcon, true);
            previewDisplay = new HalconViewRoiAdapter(previewHalcon, false);
            resultDisplay = new HalconViewRoiAdapter(resultHalcon, false);
            mainDisplay.Redraw += DrawMainOverlay;
            previewDisplay.Redraw += DrawPreviewOverlay;
            resultDisplay.Redraw += DrawResultOverlay;
            mainDisplay.RoiChanged += OnRoiChanged;
            mainHalcon.HMouseMove += OnMainMouseMove;
            mainHalcon.HMouseDown += OnMainMouseDown;

            // 重新打开参数页面时，ParamsEdgeDetection.ho_Image 可能已经由流程或上一次加载保留。
            // 新建的显示控件必须主动从参数类图像恢复显示，否则执行有图但界面没有底图。
            ShowFrameImage(true);
        }

        private static HWindowControl CreateHalconControl()
        {
            return new HWindowControl { Dock = DockStyle.Fill, BackColor = System.Drawing.Color.FromArgb(1, 3, 8) };
        }

        private void ShowFrameImage(bool fit)
        {
            if (mainDisplay == null || vm.Image == null || !vm.Image.IsInitialized()) return;

            mainDisplay.ShowImage(vm.Image, fit);
            previewDisplay.ShowImage(vm.Image, fit);
            resultDisplay.ShowImage(vm.Image, fit);
            EnsureViewRoi();
        }
        private void ShowAddFilterDialog()
        {
            AddFilterRuleDialog dialog = new AddFilterRuleDialog { Owner = Window.GetWindow(this) };
            if (dialog.ShowDialog() == true) vm.AddFilter(dialog.Rule);
        }

        private void OnLoadImageClick(object sender, RoutedEventArgs e)
        {
            // 加载图像后直接写入 ParamsEdgeDetection.ho_Image，保持和原框架界面层习惯一致。
            Microsoft.Win32.OpenFileDialog dialog = new Microsoft.Win32.OpenFileDialog { Title = "Load Image", Filter = "Image Files|*.bmp;*.jpg;*.jpeg;*.png;*.tif;*.tiff|All Files|*.*" };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
            vm.LoadImageToFrameParams(dialog.FileName);
            mainDisplay.ShowImage(vm.Image, true);
            previewDisplay.ShowImage(vm.Image, true);
            resultDisplay.ShowImage(vm.Image, true);
            EnsureViewRoi();
        }

        private void OnRunClick(object sender, RoutedEventArgs e)
        {
            
            // 页面内部按钮也走 RunFromHost，保证和宿主窗口底部执行按钮行为一致。
            RunFromHost();
        }

        private bool RunLocalOnly()
        {
            vm.RunLocalOnly();
            return vm.LastResult != null && vm.LastResult.Success;
        }

        private void OnSaveParamsClick(object sender, RoutedEventArgs e)
        {
            string filePath = PluginObject == null || PluginObject.moduleInfo == null ? (PluginParams == null ? string.Empty : PluginParams.filePath) : PluginObject.moduleInfo.filePath;
            SaveFromHost(filePath);
        }

        private void OnLoadParamsClick(object sender, RoutedEventArgs e)
        {
            // 读取框架参数 XML，读出来的是 ParamsEdgeDetection，不再读取 EdgeDetectionParams。
            ParamsEdgeDetection p = PluginParams as ParamsEdgeDetection;
            if (p == null) return;
            object read = p.Read();
            ParamsEdgeDetection loaded = read as ParamsEdgeDetection;
            if (loaded == null)
            {
                vm.StatusText = "Read params failed";
                return;
            }
            loaded.ho_Image = p.ho_Image;
            p.ho_Image = null; // 输入图所有权交给新参数对象
            loaded.filePath = p.filePath;
            EdgeDetectionParamsMapper.ReleaseOutputHObjects(p);
            if (PluginObject != null) PluginObject.SetParams(loaded);
            PluginParams = loaded;
            vm.BindFrameParams(loaded);
            if (loaded.ho_Image != null && loaded.ho_Image.IsInitialized())
            {
                mainDisplay?.ShowImage(loaded.ho_Image, true);
                previewDisplay?.ShowImage(loaded.ho_Image, true);
                resultDisplay?.ShowImage(loaded.ho_Image, true);
            }
            EnsureViewRoi();
            mainDisplay?.Repaint();
            vm.StatusText = "Read params OK";
            RefreshBindings();
        }

        private void OnFitImageClick(object sender, RoutedEventArgs e)
        {
            mainDisplay?.FitImage();
            EnsureViewRoi();
        }

        private void OnFitPreviewClick(object sender, RoutedEventArgs e) { previewDisplay?.FitImage(); }
        private void OnFitResultClick(object sender, RoutedEventArgs e) { resultDisplay?.FitImage(); }

        private void OnRoiChanged(int eventValue)
        {
            if (switchingRoi) return;
            if (eventValue != ViewROI.ROIController.EVENT_MOVING_ROI && eventValue != ViewROI.ROIController.EVENT_UPDATE_ROI && eventValue != ViewROI.ROIController.EVENT_CREATED_ROI) return;
            SaveCurrentViewRoi();
        }

        private void OnViewModelPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(vm.EditRole) || e.PropertyName == nameof(vm.ShowViewRoi) || e.PropertyName == nameof(vm.EnableLocalRoi) || e.PropertyName == nameof(vm.EnableMaskRoi) || e.PropertyName == nameof(vm.ActiveLocalIndex)) EnsureViewRoi();
            if (e.PropertyName == nameof(vm.SelectedRegion))
            {
                UpdateSelectedRegion();
                mainDisplay?.Repaint();
                previewDisplay?.Repaint();
            }
        }

        private void EnsureViewRoi()
        {
            if (mainDisplay == null || vm.Image == null || !vm.Image.IsInitialized()) return;
            switchingRoi = true;
            try
            {
                mainDisplay.SetRoiOperate(vm.ShowViewRoi);
                if (!vm.ShowViewRoi) { mainDisplay.ClearRoi(); return; }
                if (vm.EditRole == RoiEditRole.Mask)
                {
                    if (vm.SelectedMaskRoi == null || !vm.EnableMaskRoi) { mainDisplay.ClearRoi(); return; }
                    RoiParam r = vm.SelectedMaskRoi.Model;
                    mainDisplay.EnsureRectangleRoi(r.Row1, r.Col1, r.Row2, r.Col2);
                }
                else
                {
                    if (!vm.EnableLocalRoi) { mainDisplay.ClearRoi(); return; }
                    mainDisplay.EnsureRectangleRoi(vm.LocalRow1, vm.LocalCol1, vm.LocalRow2, vm.LocalCol2);
                }
            }
            finally { switchingRoi = false; }
        }

        private void SaveCurrentViewRoi()
        {
            if (mainDisplay == null || !mainDisplay.TryGetRectangleRoi(out double row1, out double col1, out double row2, out double col2)) return;
            if (vm.EditRole == RoiEditRole.Mask && vm.SelectedMaskRoi != null)
            {
                vm.SelectedMaskRoi.Row1 = row1; vm.SelectedMaskRoi.Col1 = col1; vm.SelectedMaskRoi.Row2 = row2; vm.SelectedMaskRoi.Col2 = col2;
            }
            else
            {
                vm.LocalRow1 = row1; vm.LocalCol1 = col1; vm.LocalRow2 = row2; vm.LocalCol2 = col2;
            }
        }

        private void OnMainMouseMove(object sender, HMouseEventArgs e)
        {
            if (vm.Image == null || !vm.Image.IsInitialized()) return;
            try
            {
                int row = (int)Math.Round(e.Y);
                int col = (int)Math.Round(e.X);
                HOperatorSet.GetImageSize(vm.Image, out HTuple width, out HTuple height);
                if (row < 0 || col < 0 || row >= height.I || col >= width.I) return;
                HOperatorSet.GetGrayval(vm.Image, row, col, out HTuple gray);
                vm.UpdateMouse(row, col, gray.ToString());
            }
            catch { }
        }

        private void OnMainMouseDown(object sender, HMouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right) return;
            vm.SetLastRightPoint(e.Y, e.X);
            mainDisplay?.Repaint();
        }

        private void DrawMainOverlay()
        {
            if (mainDisplay == null || vm.Image == null || !vm.Image.IsInitialized()) return;
            DrawRois(mainDisplay.HalconWindow);
            DrawFollowPoints(mainDisplay.HalconWindow);
            DrawResultRegions(mainDisplay.HalconWindow);
        }

        private void DrawPreviewOverlay()
        {
            if (previewDisplay == null || selectedRegion == null || !selectedRegion.IsInitialized()) return;
            try { HOperatorSet.SetColor(previewDisplay.HalconWindow, "magenta"); HOperatorSet.SetDraw(previewDisplay.HalconWindow, "margin"); HOperatorSet.SetLineWidth(previewDisplay.HalconWindow, 2); HOperatorSet.DispObj(selectedRegion, previewDisplay.HalconWindow); } catch { }
        }

        private void DrawResultOverlay()
        {
            if (resultDisplay == null) return;
            DrawResultRegions(resultDisplay.HalconWindow);
        }

        private void DrawRois(HWindow window)
        {
            try
            {
                EdgeDetectionFollowTransformer transformer = new EdgeDetectionFollowTransformer(vm.Parameters);
                HOperatorSet.SetDraw(window, "margin");
                HOperatorSet.SetLineWidth(window, 2);
                if (vm.Parameters.LocalRoi1.Enabled || vm.Parameters.LocalRoi2.Enabled)
                {
                    HOperatorSet.SetColor(window, "cyan");
                    // 引擎输出的并集检测域（两个启用区域合并后的范围）
                    if (vm.FrameParams != null && vm.FrameParams.m_ho_OutLocalRoiRegion != null && vm.FrameParams.m_ho_OutLocalRoiRegion.IsInitialized())
                    {
                        HOperatorSet.DispObj(vm.FrameParams.m_ho_OutLocalRoiRegion, window);
                    }
                    DrawLocalRoiRect(window, transformer, vm.Parameters.LocalRoi1, "Local 1");
                    DrawLocalRoiRect(window, transformer, vm.Parameters.LocalRoi2, "Local 2");
                }
                if (vm.EnableMaskRoi)
                {
                    HOperatorSet.SetColor(window, "magenta");
                    foreach (RoiParam mask in vm.Parameters.MaskRois)
                    {
                        if (!mask.Enabled) continue;
                        RoiParam r = transformer.TransformRect(mask);
                        HOperatorSet.DispRectangle1(window, r.Row1, r.Col1, r.Row2, r.Col2);
                        HOperatorSet.SetTposition(window, r.Row1 + 8, r.Col1 + 8);
                        HOperatorSet.WriteString(window, "Mask #" + r.Index);
                    }
                }
            }
            catch { }
        }

        private void DrawLocalRoiRect(HWindow window, EdgeDetectionFollowTransformer transformer, RoiParam roi, string label)
        {
            if (roi == null || !roi.Enabled) return;
            try
            {
                RoiParam r = transformer.TransformLocalRect(roi);
                HOperatorSet.DispRectangle1(window, r.Row1, r.Col1, r.Row2, r.Col2);
                HOperatorSet.SetTposition(window, r.Row1 + 8, r.Col1 + 8);
                HOperatorSet.WriteString(window, label);
            }
            catch { }
        }

        private void DrawFollowPoints(HWindow window)
        {
            try
            {
                HOperatorSet.SetDraw(window, "fill");
                HOperatorSet.SetColor(window, "green");
                HOperatorSet.DispCircle(window, vm.BaseRow, vm.BaseCol, 8);
                HOperatorSet.SetTposition(window, vm.BaseRow + 12, vm.BaseCol + 12);
                HOperatorSet.WriteString(window, "Base");
                HOperatorSet.SetColor(window, "yellow");
                HOperatorSet.DispCircle(window, vm.CurrentRow, vm.CurrentCol, 8);
                HOperatorSet.SetTposition(window, vm.CurrentRow + 12, vm.CurrentCol + 12);
                HOperatorSet.WriteString(window, "Current");
            }
            catch { }
        }

        private void DrawResultRegions(HWindow window)
        {
            HObject regions = null;
            ParamsEdgeDetection p = PluginParams as ParamsEdgeDetection;
            if (p != null) regions = p.m_ho_OutSelectedRegion;
            if ((regions == null || !regions.IsInitialized()) && vm.LastResult != null) regions = vm.LastResult.ResultRegions;
            if (regions == null || !regions.IsInitialized()) return;
            try
            {
                HOperatorSet.SetDraw(window, "margin");
                HOperatorSet.SetLineWidth(window, 2);
                HOperatorSet.SetColor(window, "orange");
                HOperatorSet.DispObj(regions, window);
                if (selectedRegion != null && selectedRegion.IsInitialized())
                {
                    HOperatorSet.SetColor(window, "magenta");
                    HOperatorSet.SetLineWidth(window, 4);
                    HOperatorSet.DispObj(selectedRegion, window);
                    HOperatorSet.SetLineWidth(window, 2);
                }
                HOperatorSet.SetColor(window, "white");
                foreach (BlobRegionFeature item in vm.Results)
                {
                    HOperatorSet.SetTposition(window, item.Row, item.Col);
                    HOperatorSet.WriteString(window, "Region #" + item.Index);
                }
            }
            catch { }
        }

        private void UpdateSelectedRegion()
        {
            selectedRegion?.Dispose();
            selectedRegion = null;
            HObject regions = null;
            ParamsEdgeDetection p = PluginParams as ParamsEdgeDetection;
            if (p != null) regions = p.m_ho_OutSelectedRegion;
            if ((regions == null || !regions.IsInitialized()) && vm.LastResult != null) regions = vm.LastResult.ResultRegions;
            if (vm.SelectedRegion == null || regions == null) return;
            try
            {
                HOperatorSet.CountObj(regions, out HTuple count);
                if (vm.SelectedRegion.Index > 0 && vm.SelectedRegion.Index <= count.I) HOperatorSet.SelectObj(regions, out selectedRegion, vm.SelectedRegion.Index);
            }
            catch { selectedRegion = null; }
        }

        public void DisposeView()
        {
            if (viewDisposed) return;
            viewDisposed = true;

            // selectedRegion 是界面为了高亮选中区域额外 SelectObj 出来的预览对象，可以释放。
            // 输入图像 vm.Image/ParamsEdgeDetection.ho_Image 不在这里释放。
            selectedRegion?.Dispose();
            selectedRegion = null;

            // 三个显示适配器只释放界面自己创建的显示对象和事件引用，不释放参数类里的输入/输出 HObject。
            // Halcon 控件事件是页面直接绑定的，先解绑再释放控件，避免关闭后控件事件继续持有页面实例。
            if (mainHalcon != null)
            {
                mainHalcon.HMouseMove -= OnMainMouseMove;
                mainHalcon.HMouseDown -= OnMainMouseDown;
            }
            mainDisplay?.Dispose();
            previewDisplay?.Dispose();
            resultDisplay?.Dispose();
            mainDisplay = null;
            previewDisplay = null;
            resultDisplay = null;

            // HWindowControl 是本页面创建的 WinForms 控件，关闭页面时释放控件资源。
            MainHost.Child = null;
            PreviewHost.Child = null;
            ResultHost.Child = null;
            mainHalcon?.Dispose();
            previewHalcon?.Dispose();
            resultHalcon?.Dispose();
            mainHalcon = null;
            previewHalcon = null;
            resultHalcon = null;

            localRunAwaitingCallback = false;
            vm.clearMethod();
            vm.ReleaseViewResources();
            vm.PropertyChanged -= OnViewModelPropertyChanged;
            vm.AddFilterRequested = null;
            vm = null;
            this.DataContext = null;
     
        }

        private void CommitBindings()
        {
            System.Windows.Input.FocusManager.SetFocusedElement(this, this);
            UpdateBindingSources(this);
        }

        private void UpdateBindingSources(DependencyObject parent)
        {
            if (parent == null) return;
            int count = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(parent, i);
                System.Windows.Controls.TextBox textBox = child as System.Windows.Controls.TextBox;
                if (textBox != null)
                {
                    BindingExpression expression = textBox.GetBindingExpression(System.Windows.Controls.TextBox.TextProperty);
                    if (expression != null) expression.UpdateSource();
                }
                System.Windows.Controls.CheckBox checkBox = child as System.Windows.Controls.CheckBox;
                if (checkBox != null)
                {
                    BindingExpression expression = checkBox.GetBindingExpression(System.Windows.Controls.CheckBox.IsCheckedProperty);
                    if (expression != null) expression.UpdateSource();
                }
                System.Windows.Controls.ComboBox comboBox = child as System.Windows.Controls.ComboBox;
                if (comboBox != null)
                {
                    BindingExpression expression = comboBox.GetBindingExpression(System.Windows.Controls.ComboBox.SelectedItemProperty);
                    if (expression != null) expression.UpdateSource();
                    expression = comboBox.GetBindingExpression(System.Windows.Controls.ComboBox.SelectedValueProperty);
                    if (expression != null) expression.UpdateSource();
                    expression = comboBox.GetBindingExpression(System.Windows.Controls.ComboBox.TextProperty);
                    if (expression != null) expression.UpdateSource();
                }
                UpdateBindingSources(child);
            }
        }

        public void OnPluginExecutedFromOutside(PluginExecuteCompletedEventArgs e)
        {
            if (viewDisposed || vm == null) return;
            if (e == null || PluginParams == null) return;
            if (!ReferenceEquals(e.Param, PluginParams)) return;
            if (localRunAwaitingCallback)
            {
                // 页面内部 RunFromHost 已在 finally 中统一刷新，避免同一轮执行刷新两次
                localRunAwaitingCallback = false;
                return;
            }
            AfterRun(PluginParams.m_bRunSuccess, (long)PluginParams.m_fElapsedMs);
        }
    }
}


