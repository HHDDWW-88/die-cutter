using DevMgmt.Cameras.Models;
using EHolly.FormControl;
using Frame_Core;
using Frame_MetalRun;
using FrameCommunity;
using LogTool;
using HalconDotNet;
using ScottPlot;
using ScottPlot.WinForms;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace Mef_VisionFrame
{
    /// <summary>
    /// 五金模切主界面：5 路相机 = 模切主/从（大图 + EA 图）+ 尺寸×3（只有主图）。
    /// 没有裁切纠偏工位，所以比激光模切少一行"纠偏"画面。
    ///
    /// 布局用代码搭而不是 Designer：机型之间的差异只有"哪几路相机、每路几个画面"，
    /// 一张 5 行的表比几百行控件坐标更好维护；CamDisplayUnit 表则负责"哪条图像流接到哪个格子"。
    /// </summary>
    public class UC_五金模切 : UCViewBase
    {
        private readonly VM_五金模切 VM;
        /// <summary>
        /// 显示单元只以只读快照的形式发布：界面线程整表建成后一次性换引用，
        /// 图像线程每轮取一次引用再遍历——绝不能在图像线程里遍历一个会被 Clear/Add 的 List。
        /// </summary>
        private volatile CamDisplayUnit[] displayUnits = Array.Empty<CamDisplayUnit>();

        // 主画面出图监控：只覆盖 5 路主图，仅自动模式 Running 生效；阈值可现场按产能调整
        private const int MainViewCount = 5;
        private const int DisplayStallMs = 3000;
        private const int FirstFrameGraceMs = 10000;
        private static readonly string[] MainViewNames = { "上线大图", "下线大图", "尺寸1", "尺寸2", "尺寸3" };
        private readonly int[] _lastDisplayTick = new int[MainViewCount];
        private readonly int[] _lastGrabTick = new int[MainViewCount];
        private readonly long[] _lastGrabCount = new long[MainViewCount];
        private readonly bool[] _displayAlarm = new bool[MainViewCount];
        private MetalRunState _monitorState = MetalRunState.Idle;
        private int _runningStartTick;

        // 控件必须留引用：NewDisplayWindowClass 只持有它们的 HWindow，窗体一旦被回收画面就黑掉。
        private UC_HalconWindow winUpMain;
        private UC_HalconWindow winUpEa;
        private UC_HalconWindow winDownMain;
        private UC_HalconWindow winDownEa;
        private UC_HalconWindow winSize1;
        private UC_HalconWindow winSize2;
        private UC_HalconWindow winSize3;

        // 右侧过程数据面板：EA 缺陷（主/从）、缺陷发送、尺寸结果、尺寸缺陷、尺寸发送
        private DynamicGridView dpUpEaDefect;
        private DynamicGridView dpDownEaDefect;
        private DynamicGridView dpDefectSend;
        private DynamicGridView dpSizeResult;
        private DynamicGridView dpSizeDefect;
        private DynamicGridView dpSizeSend;

        /// <summary>日志页：与激光模切共用 UC_Message（自带上限与颜色，自己消费队列）。</summary>
        private UC_Message logView;

        // ── 数据区折叠 ────────────────────────────────────────────────────────
        // 右侧数据区会挤压相机画面，所以放进可折叠区域：收起后只剩一条窄条，
        // 相机拿到整幅宽度。默认展开，且不持久化——开机就是左右分栏的状态。
        // 宽度只够画一个箭头：这条紧贴相机画面，越窄越不抢视野（文案放 ToolTip）。
        private const int RailWidth = 16;

        /// <summary>折叠条的悬停说明：窄到没有文字，必须靠提示说清它是干什么的。</summary>
        private readonly ToolTip railTips = new ToolTip
        {
            InitialDelay = 300,
            ReshowDelay = 100,
            AutoPopDelay = 6000,
        };

        /// <summary>展开态下左右两栏各自的最小宽度，拖动时不会把任何一边挤没。</summary>
        private const int MinPaneWidth = 320;

        /// <summary>开机即展开：首屏要能同时看到相机与过程数据，收起是用户主动动作。</summary>
        private bool dataExpanded = true;
        private TableLayoutPanel root;
        private Control dataHost;
        private CollapseRail rail;
        private AntdUI.Tabs dataTabs;

        /// <summary>拖拽时的虚线预览（挂在 UC 本体上，避免被列宽裁剪）。</summary>
        private Control resizePreview;

        /// <summary>
        /// 左侧相机区占可用宽度的百分比（折叠条宽度之外的部分）。
        /// 拖动改的是这个值，折叠/展开也按它复原——用户调过的比例不会被收起动作重置。
        /// </summary>
        private float dataSplitPercent = 62F;

        /// <summary>
        /// 显示线程只读这个快照：由界面线程在折叠/换页时算好写进来。
        /// 图像线程绝不能去读控件状态（Pages/SelectedIndex 都不是线程安全的）。
        /// </summary>
        private volatile bool ngDisplayEnabled;

        /// <summary>
        /// 刷新闸门按页签分流：只有"展开 + 就是当前页"才允许动 UI。
        /// 折叠时看的是相机，展开时看的也只有一个页，其余页的控件不该白刷。
        /// </summary>
        private enum DataPage { 良率统计, 缺陷过程数据, 极片过程数据, 曲线图, 缺陷图片, 日志 }

        /// <summary>页签 → 下标。只由 AddDataPage 登记，别处不要写死数字。</summary>
        private readonly Dictionary<DataPage, int> pageIndexes = new Dictionary<DataPage, int>();


        public UC_五金模切(VM_五金模切 viewModel)
        {
            VM = viewModel;

            VM.Server.InitView -= InitView;
            VM.Server.InitView += InitView;
            VM.Server.RefreshToolView -= RefreshView;
            VM.Server.RefreshToolView += RefreshView;

            // 显示线程由 Server 启动，这里只挂处理函数；队列的显示/保存/释放顺序在 CamStreamUnit.Handle 里统一
            VM.Server.thd_ImageShowAndSave.PerformWork -= ImageShowAndSave;
            VM.Server.thd_ImageShowAndSave.PerformWork += ImageShowAndSave;

            BuildLayout();
            InitView();
            StartViewTimer();
        }

        /// <summary>
        /// 显示单元必须等控件拿到窗口句柄之后再建。
        ///
        /// NewDisplayWindowClass 在构造时就把 HWindowControl.HalconWindow 交给 HWndCtrl 缓存下来；
        /// 句柄还没创建时拿到的是无效窗口，之后控件真正创建句柄、HWindowControl 重新打开窗口，
        /// HWndCtrl 仍然往旧的无效窗口画 —— 表现就是"图保存了、画面一直黑"。
        /// 激光模切的窗格是 Designer 生成的，句柄就绪得早，所以没暴露这个问题。
        /// </summary>
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);

            // 句柄可能由图像线程强制创建（ForceHandle）时进到这里，控件操作必须回界面线程
            if (InvokeRequired)
            {
                BeginInvoke((MethodInvoker)(() =>
                {
                    EnsureCameraDisplayUnits();
                    EnsureNgDisplayWindows();
                }));
                return;
            }

            EnsureCameraDisplayUnits();

            // NG 格子默认在折叠的数据区里、而且只有切到"缺陷图片"页才可见，
            // 等它自然显形再建来不及，所以这里主动把句柄建出来再挂显示对象
            EnsureNgDisplayWindows();
        }

        /// <summary>
        /// NG 显示对象必须在格子的窗口句柄就绪之后再建——规矩与 BuildDisplayUnits 相同。
        ///
        /// 隐藏控件靠 CreateControl() 建不出句柄（它先检查 Visible 直接返回），
        /// 只有取一次 Handle 才会真正走 HWindowControl.OnHandleCreated，Halcon 窗口也是那时才打开。
        /// 幂等，且本控件句柄就绪前直接跳过（构造期由 OnHandleCreated 接手）。
        /// </summary>
        private void EnsureNgDisplayWindows()
        {
            if (!IsHandleCreated) return;

            for (int cam = 0; cam < NgStations; cam++)
            {
                for (int slot = 0; slot < NgSlotsPerStation; slot++)
                {
                    NgSlot ng = ngSlots[cam, slot];
                    if (ng == null || ng.Display != null) continue;
                    if (!ForceHandle(ng.Window)) continue;

                    // HWndCtrl 构造时按控件尺寸算缩放因子：尺寸还没排出来就先不建，
                    // 展开/切页会再调一次这里（SyncDataAreaState），幂等
                    if (ng.Window.Width <= 0 || ng.Window.Height <= 0) continue;

                    NewDisplayWindowClass display = new NewDisplayWindowClass(ng.Window)
                    {
                        // 缺陷图片页支持点击放大：每格保留一份当前裁剪图的独立副本
                        KeepDisplayCopy = true,
                    };
                    display.Displayed += OnNgDisplayed;
                    ng.Display = display;
                }
            }
        }

        /// <summary>取一次 Handle 就会为隐藏控件建出窗口，CreateControl() 对 Visible=false 的控件不做事。</summary>
        private static bool ForceHandle(UC_HalconWindow window)
        {
            return window.hWindow.Handle != IntPtr.Zero;
        }

        private static bool ForceHandle(HWindowControl window)
        {
            return window.Handle != IntPtr.Zero;
        }

        #region 布局

        /// <summary>
        /// 左：相机画面（模切主/从 上下两行，尺寸三路并排）；
        /// 中：折叠条；右：数据结果区（工位统计 + 检测项统计 + 尺寸曲线）。
        ///
        /// 三列而不是 SplitContainer：折叠等价于"第三列宽度归零 + 数据区隐藏"，
        /// TableLayoutPanel 换列宽就够，不用处理 Panel2Collapsed 与最小宽度的冲突。
        /// </summary>
        private void BuildLayout()
        {
            Dock = DockStyle.Fill;

            root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 1,
                Padding = new Padding(4),
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, dataExpanded ? dataSplitPercent : 100F));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, RailWidth));
            root.ColumnStyles.Add(dataExpanded
                ? new ColumnStyle(SizeType.Percent, 100F - dataSplitPercent)
                : new ColumnStyle(SizeType.Absolute, 0F));

            dataHost = BuildDataPanel();
            dataHost.Visible = dataExpanded;

            rail = new CollapseRail { Expanded = dataExpanded, DragEnabled = dataExpanded };
            rail.ToggleRequested += ToggleDataPanel;
            rail.DragMoved += PreviewDataAreaResize;
            rail.DragCommitted += CommitDataAreaResize;
            railTips.SetToolTip(rail, "点击展开/收起数据区；展开后可左右拖动调整宽度");

            root.Controls.Add(BuildCameraPanel(), 0, 0);
            root.Controls.Add(rail, 1, 0);
            root.Controls.Add(dataHost, 2, 0);
            Controls.Add(root);

            // 拖动预览线：拖动期间只挪这条虚线，松手才动列宽，
            // 否则每移动一像素都要重排相机窗口，画面会连续闪。
            resizePreview = new Panel
            {
                Visible = false,
                Width = 2,
                Enabled = false,
                BackColor = Frame_UI.WinForms.ColorBridge.Canvas,
            };
            resizePreview.Paint += ResizePreview_Paint;
            Controls.Add(resizePreview);
            resizePreview.BringToFront();
        }

        private void ResizePreview_Paint(object sender, PaintEventArgs e)
        {
            using (Pen pen = new Pen(Frame_UI.WinForms.ColorBridge.AccentPrimary))
            {
                pen.DashStyle = System.Drawing.Drawing2D.DashStyle.Dash;
                e.Graphics.DrawLine(pen, 0, 0, 0, resizePreview.Height);
            }
        }

        /// <summary>
        /// 展开/收起只改列宽与可见性，从不重建数据区：
        /// 重建会换掉 HWindow 句柄（画面变黑）并清空曲线，等于每次折叠都把界面初始化一遍。
        /// </summary>
        private void ToggleDataPanel()
        {
            dataExpanded = !dataExpanded;
            ApplyDataPanelState();
        }

        /// <summary>
        /// 拖动中只移动预览线，不碰列宽。
        ///
        /// 直接改 ColumnStyles 会让相机那几路 HWindow 连续重排+重画，
        /// 视觉上就是整块左侧布局在闪；虚线预览把“重排”压缩到松手的一次。
        /// </summary>
        private void PreviewDataAreaResize(int deltaX)
        {
            if (!dataExpanded || root == null || resizePreview == null) return;

            int splitX = ClampSplitX(rail.Left + deltaX);
            int left = root.Left + splitX - 1;

            // 同一个像素位置不重复移动：每次移动都会让下面的相机窗口重画一条窄缝，
            // 鼠标高频移动时没必要为 1px 以内的抖动付这份代价。
            if (resizePreview.Visible && resizePreview.Left == left) return;

            resizePreview.Bounds = new Rectangle(left, root.Top, 2, root.ClientSize.Height);
            resizePreview.Visible = true;
            resizePreview.BringToFront();
        }

        /// <summary>松手才把分界线落到位。</summary>
        private void CommitDataAreaResize(int deltaX)
        {
            if (resizePreview != null) resizePreview.Visible = false;
            if (!dataExpanded || root == null) return;

            float available = root.ClientSize.Width - RailWidth - root.Padding.Horizontal;
            if (available <= MinPaneWidth * 2F) return;   // 窗口太窄，两侧都保不住，先不响应

            int splitX = ClampSplitX(rail.Left + deltaX);
            dataSplitPercent = (splitX - root.Padding.Left) * 100F / available;

            root.SuspendLayout();
            try
            {
                root.ColumnStyles[0] = new ColumnStyle(SizeType.Percent, dataSplitPercent);
                root.ColumnStyles[2] = new ColumnStyle(SizeType.Percent, 100F - dataSplitPercent);
            }
            finally
            {
                root.ResumeLayout(true);
            }
        }

        /// <summary>把分界线候选位置夹在“两侧都不小于 MinPaneWidth”的区间里。</summary>
        private int ClampSplitX(int x)
        {
            int min = root.Padding.Left + MinPaneWidth;
            int max = root.ClientSize.Width - root.Padding.Right - RailWidth - MinPaneWidth;
            if (max < min) return min;
            return Math.Max(min, Math.Min(max, x));
        }

        private void ApplyDataPanelState()
        {
            if (resizePreview != null) resizePreview.Visible = false;

            root.SuspendLayout();
            try
            {
                // 先定显隐再定列宽：数据区缩到 0 宽之前已经不可见，重排不会闪
                dataHost.Visible = dataExpanded;
                root.ColumnStyles[0] = new ColumnStyle(SizeType.Percent, dataExpanded ? dataSplitPercent : 100F);
                root.ColumnStyles[2] = dataExpanded
                    ? new ColumnStyle(SizeType.Percent, 100F - dataSplitPercent)
                    : new ColumnStyle(SizeType.Absolute, 0F);
            }
            finally
            {
                root.ResumeLayout(true);
            }

            rail.Expanded = dataExpanded;
            // 收起时数据区宽度为 0，拖动没有意义，同时把鼠标指针还原成手形
            rail.DragEnabled = dataExpanded;
            rail.Invalidate();

            SyncDataAreaState();

            // 收起期间一行没刷，展开时立刻补齐一次，否则看到的是折叠前的旧数字
            if (dataExpanded) RefreshView();
            // 曲线页由隐藏变可见时内容页可能还是空白，主动重画当前参数图
            if (dataExpanded && IsDataAreaVisible(DataPage.曲线图)) chartBoard?.RepaintCurrent();
        }

        /// <summary>
        /// 折叠状态或页签变化后调用：把"哪些区域现在该动 UI"一次算清。
        /// 显示线程与日志页只读结果，避免各处各写一份判断条件。
        /// </summary>
        private void SyncDataAreaState()
        {
            ngDisplayEnabled = IsDataAreaVisible(DataPage.缺陷图片);

            // 幂等：句柄/尺寸就绪后才真正创建；展开、切到"缺陷图片"都会走到这里补一次
            EnsureNgDisplayWindows();

            if (logView != null) logView.Paused = !IsDataAreaVisible(DataPage.日志);
        }


        /// <summary>
        /// 唯一刷新闸门：数据区展开、且目标页签就是当前页，才允许往界面上写。
        /// 折叠、或看着别的页时一律不写——UI 线程要让给相机画面合成。
        /// </summary>
        private bool IsDataAreaVisible(DataPage page)
        {
            if (!dataExpanded || dataTabs == null) return false;

            int index;
            if (!pageIndexes.TryGetValue(page, out index)) return false;

            // 页签集合刚建好、尚未选中时 SelectedIndex 可能是 -1，按第一页算
            int selected = dataTabs.SelectedIndex < 0 ? 0 : dataTabs.SelectedIndex;
            return selected == index;
        }
        /// <summary>
        /// 相机区：与激光模切一致——「线扫」页放四路线扫画面（模切主/从 × 大图/EA）2×2，
        /// 「尺寸」页放三路尺寸画面（同样 2×2，第四格留空）。
        ///
        /// 原来左右并排，两组画面互相挤宽度：线扫只剩 66%，尺寸只有 34%。
        /// 换页后当前在看的那一组拿满整个宽度，另一组只是不显示，控件本身不重建。
        /// </summary>
        private Control BuildCameraPanel()
        {
            // 七个画面先全部建好再分页：显示单元只认控件引用，页签只决定它们此刻显示在哪一页
            winUpMain = NewWindow(0, "大图");
            winUpEa = NewWindow(0, "EA图");
            winDownMain = NewWindow(1, "大图");
            winDownEa = NewWindow(1, "EA图");
            winSize1 = NewWindow(2, null);
            winSize2 = NewWindow(3, null);
            winSize3 = NewWindow(4, null);

            AntdUI.Tabs tabs = new AntdUI.Tabs
            {
                Dock = DockStyle.Fill,
                // 右边留 4px 空隙：折叠条与相机画面隔开一条窗口底色，
                // 否则那条窄栏贴在图边上，看起来像压在画面上。
                Margin = new Padding(0, 0, 4, 0),
            };
            // 页签内容可能延迟建句柄：换页时补一次显示单元与主题（都幂等）
            tabs.SelectedIndexChanged += CameraTabs_SelectedIndexChanged;

            // 页序与激光模切 tabs1 一致：线扫在前
            tabs.Pages.Add(NewTabPage("线扫", BuildDieScanPage()));
            tabs.Pages.Add(NewTabPage("尺寸", BuildSizePage()));
            return tabs;
        }

        /// <summary>线扫页：2×2，左列大图（主/从）、右列 EA 图，与激光模切 tabPage1 同序。</summary>
        private Control BuildDieScanPage()
        {
            TableLayoutPanel page = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 2,
                Margin = new Padding(0),
            };
            page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));

            page.Controls.Add(winUpMain, 0, 0);
            page.Controls.Add(winUpEa, 1, 0);
            page.Controls.Add(winDownMain, 0, 1);
            page.Controls.Add(winDownEa, 1, 1);
            return page;
        }

        /// <summary>
        /// 尺寸页：2×2，按相机名方位对齐摆格（无「左上」相机，左上格留空）：
        /// 左上格空；右上格放「右上」(Size1/cam2)，左下格放「左下」(Size3/cam4)，右下格放「右下」(Size2/cam3)。
        /// </summary>
        private Control BuildSizePage()
        {
            TableLayoutPanel page = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 2,
                Margin = new Padding(0),
            };
            page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));

            page.Controls.Add(winSize1, 1, 0); // 右上格：右上 cam2
            page.Controls.Add(winSize3, 0, 1); // 左下格：左下 cam4
            page.Controls.Add(winSize2, 1, 1); // 右下格：右下 cam3
            return page;
        }

        private void CameraTabs_SelectedIndexChanged(object sender, AntdUI.IntEventArgs e)
        {
            // 尺寸页第一次露出来，那一页的窗口句柄这时才建得出来，这里补建；已建过直接返回
            EnsureCameraDisplayUnits();
            Frame_UI.WinForms.WinFormsThemeApplier.Apply(this);
        }

        /// <summary>标题 = 相机名（+ 画面后缀）。相机名来自配置，换相机不用改界面。</summary>
        private UC_HalconWindow NewWindow(int camIndex, string suffix)
        {
            UC_HalconWindow window = new UC_HalconWindow
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(2),
                Title = BuildTitle(camIndex, suffix),
            };

            // 记下"这个格子属于哪路相机的哪个画面"，RefreshView 里按最新相机名重写标题，
            // 否则在现场改了相机名之后，画面标题会一直停在启动时的旧名字。
            titledWindows.Add(new Tuple<UC_HalconWindow, int, string>(window, camIndex, suffix));
            return window;
        }

        private static string BuildTitle(int camIndex, string suffix)
        {
            string title = Service_Camera.GetCam_Name(camIndex);
            if (!string.IsNullOrEmpty(suffix)) title += "-" + suffix;
            return title;
        }

        private void RefreshTitles()
        {
            foreach (Tuple<UC_HalconWindow, int, string> item in titledWindows)
            {
                string title = BuildTitle(item.Item2, item.Item3);
                if (item.Item1.Title != title) item.Item1.Title = title;
            }
        }

        #endregion

        #region 右侧数据区

        /// <summary>两个工位的汇总：总数 / OK / NG / 优率，与激光模切的 4 个标签一一对应。</summary>
        private Label lb_num1, lb_OK1, lb_ng1, lb_yield1;
        private Label lb_num3, lb_OK3, lb_ng3, lb_yield3;

        private DataGridView dg_DefectStatistics;
        private DataGridView dg_SizeStatistics;

        /// <summary>
        /// NG 缺陷图页：上线/下线各 8 格，新图按轮转写入下一格，屏上始终是最近 8 张。
        /// 尺寸三路的 NG 图只保存不显示（缺陷图片页只放上下线）。
        /// </summary>
        private const int NgStations = 2;
        private const int NgSlotsPerStation = 8;
        private const int NgColumns = 4;

        /// <summary>缺陷图标题字体：格子窄，必须用小字号才能放全“类别：MM-dd / HH:mm:ss.fff”。</summary>
        private static readonly Font NgTitleFont = new Font("Microsoft YaHei", 8.5F);

        /// <summary>一个 NG 缺陷图格子：标题、图像窗口、显示对象。</summary>
        private sealed class NgSlot
        {
            public HWindowControl Window;
            public Label Title;
            public NewDisplayWindowClass Display;
        }

        private readonly NgSlot[,] ngSlots = new NgSlot[NgStations, NgSlotsPerStation];

        /// <summary>整图查看层单实例：每次点击都新建 Halcon 窗口会在多次点击后黑屏。</summary>
        private Form ngOverlayForm;
        private HWindowControl ngOverlayWindow;
        private HObject ngOverlayImage;

        /// <summary>
        /// 尺寸曲线页：所有机型共用 UC_SizeCurveBoard（两组页签、参数页标签在底部）。
        /// 本类只负责把它挂进右栏、把配方项喂进去，不再自己建图。
        /// </summary>
        private UC_SizeCurveBoard chartBoard;
        private string _sizeResultTitleSignature;

        private readonly List<Tuple<UC_HalconWindow, int, string>> titledWindows = new List<Tuple<UC_HalconWindow, int, string>>();

        private Timer viewTimer;

        /// <summary>
        /// 右栏页签与激光模切一一对应（不含裁切过程数据）：
        /// 良率统计 / 缺陷过程数据 / 极片过程数据 / 曲线图 / 缺陷图片 / 日志。
        /// </summary>
        private Control BuildDataPanel()
        {
            return BuildDataTabs();
        }

        private Control BuildDataTabs()
        {
            // 与激光模切同一个容器：AntdUI.Tabs（激光右栏 tabs2 也是它），页签外观才一致
            AntdUI.Tabs tabs = new AntdUI.Tabs { Dock = DockStyle.Fill };
            dataTabs = tabs;
            // AntdUI 页签内容可能懒创建/延迟建句柄：换页时对整棵子树重发一次主题（幂等）。
            tabs.SelectedIndexChanged += delegate { Frame_UI.WinForms.WinFormsThemeApplier.Apply(this); };

            dg_DefectStatistics = NewStatisticsGrid(VM.Data.DefectStation_BindingDatas);
            dg_SizeStatistics = NewStatisticsGrid(VM.Data.SizeStation_BindingDatas);

            // 曲线页：所有机型共用 UC_SizeCurveBoard —— 两级页签由它自己建，
            // 参数页标签在底部，本类只把配方项喂进去。
            chartBoard = new UC_SizeCurveBoard(VM.Data.chartUIUser) { Dock = DockStyle.Fill };

            dpUpEaDefect = new DynamicGridView { Dock = DockStyle.Fill };
            dpDownEaDefect = new DynamicGridView { Dock = DockStyle.Fill };
            dpDefectSend = new DynamicGridView { Dock = DockStyle.Fill };
            dpSizeResult = new DynamicGridView { Dock = DockStyle.Fill };
            dpSizeDefect = new DynamicGridView { Dock = DockStyle.Fill };
            dpSizeSend = new DynamicGridView { Dock = DockStyle.Fill };

            AddDataPage(tabs, DataPage.良率统计, "良率统计", BuildYieldPage());

            // 顺序与激光模切一致：A 面 → B 面 → 发送（激光 tableLayoutPanel6）
            AddDataPage(tabs, DataPage.缺陷过程数据, "缺陷过程数据", BuildSectionStack(
                new[] { "A线扫缺陷过程数据", "B线扫缺陷过程数据", "缺陷工位通讯数据" },
                new Control[] { dpUpEaDefect, dpDownEaDefect, dpDefectSend }));

            // 顺序与激光模切一致：尺寸结果 → 尺寸缺陷 → 发送（激光 tableLayoutPanel9）
            AddDataPage(tabs, DataPage.极片过程数据, "极片过程数据", BuildSectionStack(
                new[] { "极片尺寸过程数据", "极片缺陷过程数据", "极片尺寸工位通讯数据" },
                new Control[] { dpSizeResult, dpSizeDefect, dpSizeSend }));

            AddDataPage(tabs, DataPage.曲线图, "曲线图", chartBoard);
            AddDataPage(tabs, DataPage.缺陷图片, "缺陷图片", BuildNgPanel());

            // 日志页与激光模切同一套控件（UC_Message 自带定时器，消费 MessageNotify 的报警/调试/错误/通讯队列）
            logView = new UC_Message { Dock = DockStyle.Fill, Margin = new Padding(4) };
            // 五金不走 MessageNotify 的停机报警队列（告警走 AlertCenter/Form_告警），
            // 默认落在“调试”页，避免一打开就停在永远为空的“报警”页。
            logView.SetTabIndexSilent(1);
            AddDataPage(tabs, DataPage.日志, "日志", logView);

            // 换页 = 换一批要刷的控件：闸门重算一次，然后只补刷新页那一份
            tabs.SelectedIndexChanged += DataTabs_SelectedIndexChanged;
            return tabs;
        }

        /// <summary>
        /// 页签登记：页面顺序只在这里确定，闸门表跟着填。
        /// 用 IndexOf 而不是计数器，页面以后插到中间也不会错位。
        /// </summary>
        private void AddDataPage(AntdUI.Tabs tabs, DataPage kind, string title, Control content)
        {
            AntdUI.TabPage page = NewTabPage(title, content);
            tabs.Pages.Add(page);
            pageIndexes[kind] = tabs.Pages.IndexOf(page);
        }

        private void DataTabs_SelectedIndexChanged(object sender, AntdUI.IntEventArgs e)
        {
            SyncDataAreaState();
            RefreshView();   // 刚切到的那一页立刻补齐，不用等下一个 500ms 节拍
            // 曲线页内容懒创建：切过来时主动重画，否则要再点一次底部参数页才出图
            if (IsDataAreaVisible(DataPage.曲线图)) chartBoard?.RepaintCurrent();
        }



        /// <summary>
        /// 良率统计页：与激光模切一致，两个工位左右并排（激光 tableLayoutPanel2 = 2 列），
        /// 每块从上到下是 标题条 → 优率/总数/OK/NG 四行（左标题右数值）→ 统计表。
        /// </summary>
        private Control BuildYieldPage()
        {
            TableLayoutPanel page = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(0),
            };
            page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));

            page.Controls.Add(BuildStationYield("缺陷检测工位", dg_DefectStatistics,
                out lb_num1, out lb_OK1, out lb_ng1, out lb_yield1), 0, 0);
            page.Controls.Add(BuildStationYield("极片检测工位（缺陷>尺寸）", dg_SizeStatistics,
                out lb_num3, out lb_OK3, out lb_ng3, out lb_yield3), 1, 0);
            return page;
        }

        private static Control BuildStationYield(string title, DataGridView grid,
            out Label num, out Label ok, out Label ng, out Label yield)
        {
            TableLayoutPanel block = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 6,
                Margin = new Padding(2),
            };
            block.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            block.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            block.RowStyles.Add(new RowStyle(SizeType.Absolute, 35F));
            for (int i = 0; i < 4; i++)
            {
                block.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));
            }
            block.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            AntdUI.Divider divider = NewDivider(title);
            block.SetColumnSpan(divider, 2);
            block.Controls.Add(divider, 0, 0);

            yield = NewValueLabel();
            num = NewValueLabel();
            ok = NewValueLabel();
            ng = NewValueLabel();

            block.Controls.Add(NewCaptionLabel("优率："), 0, 1);
            block.Controls.Add(yield, 1, 1);
            block.Controls.Add(NewCaptionLabel("总数："), 0, 2);
            block.Controls.Add(num, 1, 2);
            block.Controls.Add(NewCaptionLabel("OK："), 0, 3);
            block.Controls.Add(ok, 1, 3);
            block.Controls.Add(NewCaptionLabel("NG："), 0, 4);
            block.Controls.Add(ng, 1, 4);

            grid.Dock = DockStyle.Fill;
            block.SetColumnSpan(grid, 2);
            block.Controls.Add(grid, 0, 5);
            return block;
        }

        /// <summary>左侧标题：右对齐，与激光模切 label1..4 一致。</summary>
        private static Label NewCaptionLabel(string caption)
        {
            return new Label
            {
                Dock = DockStyle.Fill,
                Text = caption,
                TextAlign = ContentAlignment.MiddleRight,
                Margin = new Padding(0),
            };
        }

        /// <summary>右侧数值：左对齐，内容由 RefreshStatistics 每 500ms 写。</summary>
        private static Label NewValueLabel()
        {
            return new Label
            {
                Dock = DockStyle.Fill,
                Text = "0",
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0),
            };
        }

        /// <summary>过程数据页的分区标题条，用激光同款 AntdUI.Divider。颜色不写死，跟随全局深色方案。</summary>
        private static AntdUI.Divider NewDivider(string title)
        {
            return new AntdUI.Divider
            {
                Dock = DockStyle.Fill,
                Text = title,
                Margin = new Padding(0),
            };
        }

        /// <summary>
        /// 过程数据页：若干块"标题条 + 滚动面板"上下排列，结构与激光模切
        /// tableLayoutPanel6 / tableLayoutPanel9（1 列、标题 30px + 内容自适应）一致。
        /// 数据由界面线程定时从 Model 的队列取出，Server 不引用任何界面对象。
        /// </summary>
        private static Control BuildSectionStack(string[] titles, Control[] contents)
        {
            TableLayoutPanel grid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = titles.Length * 2,
                Margin = new Padding(0),
            };

            for (int i = 0; i < titles.Length; i++)
            {
                grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));
                grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F / titles.Length));

                grid.Controls.Add(NewDivider(titles[i]), 0, i * 2);

                contents[i].Dock = DockStyle.Fill;
                grid.Controls.Add(contents[i], 0, i * 2 + 1);
            }
            return grid;
        }

        /// <summary>
        /// 缺陷图片页：上线/下线各一区、每区 8 格。图是缺陷裁剪小图（CropImage），
        /// 新图按轮转写入下一格，屏上始终是最近 8 张；标题由显示完成事件即时更新。
        /// </summary>
        private Control BuildNgPanel()
        {
            return BuildSectionStack(
                new[] { "上线扫缺陷图片", "下线扫缺陷图片" },
                new Control[] { BuildNgRegion(FindLineCam("上线")), BuildNgRegion(FindLineCam("下线")) });
        }

        /// <summary>
        /// 按相机名找上线/下线两路：现场配置里 cam0/cam1 的名字与 Profile 工位顺序可能相反，
        /// 区域必须跟实际相机名走，否则“上线区”会显示下线图。
        /// </summary>
        private static int FindLineCam(string keyword)
        {
            for (int cam = 0; cam < NgStations; cam++)
            {
                if ((Service_Camera.GetCam_Name(cam) ?? "").Contains(keyword)) return cam;
            }
            return keyword == "上线" ? 0 : 1;
        }

        /// <summary>一区的 8 格：4 列 × 2 行。格子控件只建一次，后续只换图不重建。</summary>
        private Control BuildNgRegion(int camIndex)
        {
            int rowCount = NgSlotsPerStation / NgColumns;
            TableLayoutPanel grid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = NgColumns,
                RowCount = rowCount,
                Margin = new Padding(0),
            };
            for (int i = 0; i < NgColumns; i++)
            {
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F / NgColumns));
            }
            for (int i = 0; i < rowCount; i++)
            {
                grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F / rowCount));
            }

            for (int slot = 0; slot < NgSlotsPerStation; slot++)
            {
                grid.Controls.Add(BuildNgTile(camIndex, slot), slot % NgColumns, slot / NgColumns);
            }
            return grid;
        }

        /// <summary>
        /// 单格 = 日期时间标题 + 带边框的图像窗口。不用 UC_HalconWindow：
        /// 它自带的标题栏会被 RefreshTitles 每 500ms 改写，且占掉小格高度。
        /// </summary>
        private Control BuildNgTile(int camIndex, int slot)
        {
            TableLayoutPanel tile = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                Margin = new Padding(3),
            };
            // 必须显式给单列定宽：默认 AutoSize 会让标题按文本首选宽度撑出格子，压到相邻格
            tile.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            tile.RowStyles.Add(new RowStyle(SizeType.Absolute, 36F));
            tile.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            Label title = new NgTitleLabel
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = NgTitleFont,
                Text = "—",
                TextAlign = ContentAlignment.MiddleCenter,
                Margin = new Padding(0),
            };

            HWindowControl image = new HWindowControl
            {
                Dock = DockStyle.Fill,
                BackColor = Color.Black,
                BorderStyle = BorderStyle.FixedSingle,
                Margin = new Padding(0),
                Name = "NG_" + camIndex + "_" + slot,
            };

            // 单击展开：记录按下位置，位移超过阈值视为 Halcon 拖动平移，不弹大图
            Point down = Point.Empty;
            image.MouseDown += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) down = e.Location;
            };
            image.MouseUp += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                if (Math.Abs(e.X - down.X) > 4 || Math.Abs(e.Y - down.Y) > 4) return;
                ShowNgLargeImage(camIndex, slot);
            };

            tile.Controls.Add(title, 0, 0);
            tile.Controls.Add(image, 0, 1);

            ngSlots[camIndex, slot] = new NgSlot { Window = image, Title = title };
            return tile;
        }

        /// <summary>标题标签双缓冲，避免每张新缺陷图更新标题时闪一下。</summary>
        private sealed class NgTitleLabel : Label
        {
            public NgTitleLabel()
            {
                AutoSize = false;
                DoubleBuffered = true;
            }
        }

        private static AntdUI.TabPage NewTabPage(string title, Control content)
        {
            AntdUI.TabPage page = new AntdUI.TabPage { Text = title, Dock = DockStyle.Fill };
            content.Dock = DockStyle.Fill;
            page.Controls.Add(content);
            return page;
        }

        /// <summary>
        /// 统计表。行由 Model 按配方建好（检测项 / 数量 / 占比）；
        /// 列手动建，避免默认用属性名当表头（显示成 Name/Count/Ratio）。
        /// </summary>
        private static DataGridView NewStatisticsGrid(BindingList<QualityData> source)
        {
            DataGridView grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AutoGenerateColumns = false,
                DataSource = source,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BackgroundColor = SystemColors.Window,
                BorderStyle = BorderStyle.None,
            };

            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "检测项", DataPropertyName = "Name", FillWeight = 50 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "数量", DataPropertyName = "Count", FillWeight = 25 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "占比", DataPropertyName = "Ratio", FillWeight = 25 });
            return grid;
        }

        /// <summary>
        /// 配方尺寸项：曲线的唯一数据源。建页签、分组、刷标线都在共用控件 UC_SizeCurveBoard 里，
        /// 本类不再自己建图，也不自己判断分组。
        /// </summary>
        private IList<SizeCraftStation_DieCuttingCut> SizeItems()
        {
            return VM.Data.Craft?.Get_Station3_SizeCrafts_Runtime();
        }

        /// <summary>按路取下一格 NG 显示窗口；每显示一张推进一格，8 格循环。</summary>
        /// <remarks>shortcut: 8 格是轮转集合，不按时间排序；要按时间排序需改成有序环形缓冲并整组重绘。</remarks>
        private Func<NewDisplayWindowClass> NewNgPool(int camIndex)
        {
            int slotIndex = 0;
            return () =>
            {
                NgSlot slot = ngSlots[camIndex, slotIndex % NgSlotsPerStation];
                slotIndex++;
                return slot.Display;
            };
        }

        /// <summary>显示完成（UI 线程）：把该格标题更新成当前缺陷的类别与时间。</summary>
        private void OnNgDisplayed(NewDisplayWindowClass display)
        {
            for (int cam = 0; cam < NgStations; cam++)
            {
                for (int slot = 0; slot < NgSlotsPerStation; slot++)
                {
                    NgSlot ng = ngSlots[cam, slot];
                    if (ng == null || !ReferenceEquals(ng.Display, display)) continue;
                    UpdateNgTitle(ng);
                    return;
                }
            }
        }

        private static void UpdateNgTitle(NgSlot ng)
        {
            ShowHalconWindow info = ng.Display?.ShowWindowInfo;
            string name = string.IsNullOrWhiteSpace(info?.m_strDefectName) ? "未分类" : info.m_strDefectName;
            DateTime time = info?.m_dtDefectTime ?? DateTime.MinValue;
            // 两行标题：第一行“类别：MM-dd”，第二行“HH:mm:ss.fff”；
            // 格子较窄，单行放不下完整日期时间
            string text = time == DateTime.MinValue
                ? name + "：—"
                : name + "：" + time.ToString("MM-dd") + Environment.NewLine + time.ToString("HH:mm:ss.fff");
            if (ng.Title.Text != text) ng.Title.Text = text;
        }

        /// <summary>点击小图：把当前保留的整图预览复制一份，交给单实例覆盖层放大。</summary>
        private void ShowNgLargeImage(int camIndex, int slot)
        {
            NgSlot ng = ngSlots[camIndex, slot];
            HObject image;
            if (ng?.Display == null || !ng.Display.TryCopyDisplayImage(out image)) return;
            ShowNgOverlay(image);
        }

        /// <summary>
        /// 无边框黑底覆盖主窗体，按比例居中放大；点图片外的黑色区域隐藏。
        /// 窗体和 HWindowControl 只建一次：反复新建 Halcon 窗口会在多次点击后黑屏。
        /// 图片是缺陷整图预览（带缺陷标注），不是缺陷小图。
        /// </summary>
        private void ShowNgOverlay(HObject image)
        {
            if (image == null || !image.IsInitialized())
            {
                image?.Dispose();
                return;
            }

            if (ngOverlayForm == null || ngOverlayForm.IsDisposed)
            {
                ngOverlayWindow = new HWindowControl { BackColor = Color.Black };
                ngOverlayForm = new Form
                {
                    FormBorderStyle = FormBorderStyle.None,
                    StartPosition = FormStartPosition.Manual,
                    ShowInTaskbar = false,
                    BackColor = Color.Black,
                };
                ngOverlayForm.Controls.Add(ngOverlayWindow);
                ngOverlayForm.MouseClick += delegate { ngOverlayForm.Hide(); };
            }

            Form owner = FindForm();
            Rectangle area = owner != null
                ? owner.RectangleToScreen(owner.ClientRectangle)
                : Screen.PrimaryScreen.Bounds;
            ngOverlayForm.Bounds = area;

            HOperatorSet.GetImageSize(image, out HTuple imageWidth, out HTuple imageHeight);
            int imgWidth = imageWidth.I;
            int imgHeight = imageHeight.I;
            if (imgWidth <= 0 || imgHeight <= 0)
            {
                image.Dispose();
                return;
            }

            double scale = Math.Min(area.Width * 0.8 / imgWidth, area.Height * 0.8 / imgHeight);
            int dispWidth = Math.Max(1, (int)(imgWidth * scale));
            int dispHeight = Math.Max(1, (int)(imgHeight * scale));
            ngOverlayWindow.Bounds = new Rectangle(
                (area.Width - dispWidth) / 2,
                (area.Height - dispHeight) / 2,
                dispWidth,
                dispHeight);

            HObject oldImage = ngOverlayImage;
            ngOverlayImage = image;
            oldImage?.Dispose();

            if (!ngOverlayForm.Visible)
            {
                if (owner != null) ngOverlayForm.Show(owner);
                else ngOverlayForm.Show();
            }
            else
            {
                ngOverlayForm.BringToFront();
            }

            // 延迟到窗体消息处理后再画：首次 Show 时 HWindowControl 的 Halcon 窗口刚建好。
            ngOverlayWindow.BeginInvoke((MethodInvoker)(() =>
            {
                if (ngOverlayForm == null || ngOverlayForm.IsDisposed) return;
                if (ngOverlayImage == null || !ngOverlayImage.IsInitialized()) return;
                try
                {
                    HOperatorSet.GetImageSize(ngOverlayImage, out HTuple w, out HTuple h);
                    HOperatorSet.SetPart(ngOverlayWindow.HalconWindow, 0, 0, h.I - 1, w.I - 1);
                    HOperatorSet.DispObj(ngOverlayImage, ngOverlayWindow.HalconWindow);
                }
                catch
                {
                    // 窗体/窗口已销毁时忽略
                }
            }));
        }

        /// <summary>
        /// 每 500ms 刷一次：统计数字与曲线标线。
        /// 判定没接入前这里数字一直是 0，但界面结构、配方项都在位，接上判定即出数。
        /// </summary>
        private void StartViewTimer()
        {
            viewTimer = new Timer { Interval = 500 };
            viewTimer.Tick += (s, e) => RefreshView();
            viewTimer.Start();
        }

        private void RefreshStatistics()
        {
            // 缺陷分布由流程线程累加，这里在界面线程刷进表里，避免跨线程更新绑定集合
            VM.Data.ApplyCounts();

            FillStation(lb_num1, lb_OK1, lb_ng1, lb_yield1, VM.Data.Station1_StatisticalData);
            FillStation(lb_num3, lb_OK3, lb_ng3, lb_yield3, VM.Data.Station3_StatisticalData);
        }

        /// <summary>一组数值标签：优率 / 总数 / OK / NG（与激光模切同义，标题在左列）。</summary>
        private static void FillStation(Label num, Label ok, Label ng, Label yield, StatisticalData data)
        {
            yield.Text = (data?.Yield ?? 0).ToString("0.00") + "%";
            num.Text = (data?.SumupCount ?? 0).ToString("0");
            ok.Text = (data?.OKCount ?? 0).ToString("0");
            ng.Text = (data?.NGCount ?? 0).ToString("0");
        }

        #endregion

        #region 显示单元

        /// <summary>
        /// 相机画面现在住在页签里，非当前页的控件句柄建得晚；
        /// 而 HWndCtrl 在构造时就把句柄缓存走了 —— 句柄晚建等于那一格永远黑屏。
        /// 所以先逐个把句柄逼出来，七格全就绪才建显示单元。
        ///
        /// 幂等，且 RefreshView 的 500ms 节拍也会调：句柄是随页签首次显示才出现的，
        /// 一次没凑齐就等下一个节拍，不在界面上留半张表。
        /// </summary>
        private void EnsureCameraDisplayUnits()
        {
            if (!IsHandleCreated || displayUnits.Length != 0) return;

            UC_HalconWindow[] windows =
            {
                winUpMain, winUpEa, winDownMain, winDownEa, winSize1, winSize2, winSize3,
            };

            foreach (UC_HalconWindow window in windows)
            {
                // 取一次 Handle 才会走 HWindowControl.OnHandleCreated，Halcon 窗口那时才打开
                if (window == null || !ForceHandle(window)) return;
            }

            BuildDisplayUnits();
        }

        private void BuildDisplayUnits()
        {
            if (displayUnits.Length != 0) return;

            CamImageQueues[] cams = VM.Data.Cams;
            if (cams == null || cams.Length < 5) return;

            // 先在局部表里建满，最后一次性发布：图像线程永远看不到"建了一半"的表
            var units = new List<CamDisplayUnit>(5);
            AddUnit(units, 0, "线扫", cams[0], winUpMain, winUpEa);
            AddUnit(units, 1, "线扫", cams[1], winDownMain, winDownEa);
            AddUnit(units, 2, "面阵", cams[2], winSize1, null);
            AddUnit(units, 3, "面阵", cams[3], winSize2, null);
            AddUnit(units, 4, "面阵", cams[4], winSize3, null);

            // 只订阅 5 路主图：画面真正绘制才触发，缩放/拖动不会刷新监控时间
            foreach (CamDisplayUnit unit in units)
            {
                int camIndex = unit.CamIndex;
                unit.Main.FixedWindow.Displayed += _ => _lastDisplayTick[camIndex] = Environment.TickCount;
            }

            displayUnits = units.ToArray();
        }

        /// <summary>
        /// 一路相机一行。eaWindow 为 null 表示该路没有 EA 图（尺寸相机）。
        /// NG 缺陷图当前没有产出方（没有缺陷判定算法），先不接，避免界面上出现永远空着的轮播格子。
        /// </summary>
        private void AddUnit(List<CamDisplayUnit> units, int camIndex, string tabGroup, CamImageQueues queues,
                             UC_HalconWindow mainWindow, UC_HalconWindow eaWindow)
        {
            NewDisplayWindowClass mainDisplay = new NewDisplayWindowClass(mainWindow);
            NewDisplayWindowClass eaDisplay = eaWindow == null ? null : new NewDisplayWindowClass(eaWindow);

            CamDisplayUnit unit = new CamDisplayUnit
            {
                CamIndex = camIndex,
                TabGroup = tabGroup,
                Titles = { CamTitleSlot.Of(mainWindow) },
                // 线扫原图只存不显：拼图要用它，但界面不展示
                RawSaveOnly = eaWindow != null ? CamStreamUnit.SaveOnly(queues.RawSave, queues.RawDispose) : null,
                Main = CamStreamUnit.ShowAt(
                    mainDisplay,
                    queues.MainShow, queues.MainSave, queues.MainDispose,
                    queues.MainScreenshotSave, queues.MainHighScreenshot),
            };

            if (eaWindow != null)
            {
                unit.Titles.Add(CamTitleSlot.Of(eaWindow));
                unit.Ea = CamStreamUnit.ShowAt(
                    eaDisplay,
                    queues.EaShow, queues.EaSave, queues.EaDispose,
                    queues.EaScreenshotSave, queues.EaHighScreenshot);
            }

            // NG 缺陷图：上下线各 8 格轮转；尺寸三路只保存不显示，但仍要消费 NgShow 避免队列堆积。
            // 池不参与截图（截图会二次取格导致串位）
            unit.Ng = camIndex < NgStations
                ? CamStreamUnit.RotateAt(NewNgPool(camIndex), queues.NgShow, queues.NgSave, queues.NgDispose)
                : CamStreamUnit.RotateAt(() => null, queues.NgShow, queues.NgSave, queues.NgDispose);

            // 仿真同样走生产显示/保存链路（不再只保留最新帧、不再丢弃原图），便于仿真测试落盘核对；
            // 保存/截图是否落盘仍由界面 IsSave/IsScreenshot 开关控制。
            /* 仿真分流（LatestWins 只留最新帧、原图直接释放）已停用，仿真与真机同一条 FIFO 链路：
            if (Project.Instance.Is_simulation)
            {
                // 仿真主图/EA 只保留最新帧；原图只存不显直接释放；NG 轮播保持 FIFO。
                if (unit.RawSaveOnly != null) unit.RawSaveOnly.Mode = DisplayMode.Simulation;
                unit.Main.Mode = DisplayMode.Simulation;
                unit.Main.SimSlot = CreateSimSlot(mainDisplay);
                if (unit.Ea != null)
                {
                    unit.Ea.Mode = DisplayMode.Simulation;
                    unit.Ea.SimSlot = CreateSimSlot(eaDisplay);
                }
            }
            */

            units.Add(unit);
        }

        private static LatestWinsSlot<ShowHalconWindow> CreateSimSlot(NewDisplayWindowClass window)
        {
            return new LatestWinsSlot<ShowHalconWindow>(
                window.BeginInvokeSim,
                window.PaintSimFrame,
                w => w.Dispose(),
                window.ClearSimFrameReference,
                ex => MessageNotify.AddDebugLog("仿真显示异常：" + ex.Message));
        }

        #endregion

        #region 线程回调

        public void ImageShowAndSave()
        {
            if (IsDisposed || Disposing) return;

            // 只读一次快照：折叠/换页与显示单元重建都由界面线程写，这里取到的是不可变数组
            bool drawNg = ngDisplayEnabled;
            CamDisplayUnit[] snapshot = displayUnits;

            // 仿真停止产图（Idle/结束清场后）释放最后一张驻留大图；
            // 暂停/故障暂停时 Is_Run 仍为 true，保留最后一帧供诊断。
            bool clearSimDisplay = Project.Instance.Is_simulation && !Project.Instance.Is_Run;

            foreach (CamDisplayUnit unit in snapshot)
            {
                if (clearSimDisplay)
                {
                    if (unit.Main != null) unit.Main.ClearSimulationDisplay();
                    if (unit.Ea != null) unit.Ea.ClearSimulationDisplay();
                }

                CamStreamUnit.Handle(unit.RawSaveOnly);
                CamStreamUnit.Handle(unit.Main);
                CamStreamUnit.Handle(unit.Ea);
                CamStreamUnit.Handle(unit.Ng, drawNg);
            }
        }

        public override void InitView()
        {
            // 统计表的行由配方决定（换了配方要重建），曲线页签由共用控件按签名自行重建
            VM.Data.Reset_StationStatistics();
            InitDetailPanels();
            RefreshStatistics();
            chartBoard?.Reset();          // 换卷：清掉上一轮的波形，页签按新配方重建
            chartBoard?.Sync(SizeItems());
            SyncDataAreaState();
            ClearNgSlots();               // 换卷：清掉上一卷的缺陷图和标题
        }

        /// <summary>工艺配方保存后刷新配方派生显示：保留本卷累计统计，不清曲线与 NG 格。</summary>
        public override void OnRecipeChanged()
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                if (IsHandleCreated) BeginInvoke(new Action(OnRecipeChanged));
                return;
            }

            VM.Data.RefreshStationStatisticsForRecipeChange();
            RefreshStatistics();

            List<string> sizeTitles = VM.Data.Station3_Title_Size;
            string currentSignature = string.Join("|", sizeTitles);
            if (!string.Equals(currentSignature, _sizeResultTitleSignature, StringComparison.Ordinal))
            {
                NDataPanelViewModel.Init(dpSizeResult, sizeTitles.ToArray(), 15);
                _sizeResultTitleSignature = currentSignature;
            }

            chartBoard?.Sync(SizeItems());
            SyncDataAreaState();
        }

        /// <summary>换卷清空 16 格；事件可能从后台线程进来，控件操作先回 UI 线程。</summary>
        private void ClearNgSlots()
        {
            if (InvokeRequired)
            {
                if (IsHandleCreated) BeginInvoke((MethodInvoker)(() => ClearNgSlots()));
                return;
            }

            for (int cam = 0; cam < NgStations; cam++)
            {
                for (int slot = 0; slot < NgSlotsPerStation; slot++)
                {
                    NgSlot ng = ngSlots[cam, slot];
                    if (ng == null) continue;
                    ng.Display?.ClearDisplay();
                    ng.Title.Text = "—";
                }
            }
        }


        /// <summary>
        /// 明细面板的表头随配方变化（尺寸项名会变），所以换配方后要重建列。
        /// 重建会清空面板内容，这是预期行为：旧配方的列对不上新数据。
        /// </summary>
        private void InitDetailPanels()
        {
            // 参数与激光模切一致：80ms 数据间隔、最多 15 行
            NDataPanelViewModel.Init(dpUpEaDefect, VM.Data.Station1_DefectTitle.ToArray(), 15);
            NDataPanelViewModel.Init(dpDownEaDefect, VM.Data.Station1_DefectTitle.ToArray(), 15);
            NDataPanelViewModel.Init(dpDefectSend, VM.Data.Station1_CamSendTitle.ToArray(), 15);
            List<string> sizeTitles = VM.Data.Station3_Title_Size;
            NDataPanelViewModel.Init(dpSizeResult, sizeTitles.ToArray(), 15);
            _sizeResultTitleSignature = string.Join("|", sizeTitles);
            NDataPanelViewModel.Init(dpSizeDefect, VM.Data.Station3_DefectTitle.ToArray(), 15);
            NDataPanelViewModel.Init(dpSizeSend, VM.Data.Station3_CamSendTitle.ToArray(), 15);

            // 双击缺陷明细行打开缺陷小图。与激光模切一致：只对"缺陷明细"面板生效，
            // 尺寸结果/发送日志面板没有图片路径列。
            BindDefectRowDoubleClick(dpUpEaDefect);
            BindDefectRowDoubleClick(dpDownEaDefect);
            BindDefectRowDoubleClick(dpSizeDefect);
        }

        /// <summary>先减后加，保证换配方（InitView 会重复调用）不会重复订阅。</summary>
        private void BindDefectRowDoubleClick(DynamicGridView panel)
        {
            if (panel == null) return;

            panel.RowDoubleClick -= DefectRowDoubleClick;
            panel.RowDoubleClick += DefectRowDoubleClick;
        }

        /// <summary>
        /// 缺陷明细行双击：倒数第二列是"是否保存"，最后一列是缺陷小图的完整路径。
        /// 只有真的存了盘才打开，否则弹提示——存图未开启时路径是规划路径，文件不存在。
        /// </summary>
        private void DefectRowDoubleClick(object sender, DynamicGridRowEventArgs e)
        {
            string[] values = e.Values;
            if (values == null || values.Length < 2) return;

            string savedFlag = values[values.Length - 2];
            string filePath = values[values.Length - 1];

            if (!string.Equals(savedFlag, "True", StringComparison.OrdinalIgnoreCase)) return;

            Frame_Core.ShellPathLauncher.OpenFile(filePath, "缺陷图片");
        }

        public override void RefreshView()
        {
            // 单步在后台线程触发 StateChanged，事件可能从这里进来；控件操作必须回界面线程
            if (InvokeRequired)
            {
                if (IsHandleCreated) BeginInvoke((MethodInvoker)(() => RefreshView()));
                return;
            }

            EnsureCameraDisplayUnits();   // 句柄随页签显示才就绪，凑齐了才建显示单元
            RefreshTitles();    // 相机标题跟折叠无关，照刷

            // 每个区域各自过闸门：收起或不在该页时只排空队列，不往界面上写
            if (IsDataAreaVisible(DataPage.良率统计)) RefreshStatistics();
            // 曲线页收起时不建图、不刷标线；点开那一刻签名对不上就一次建好
            if (IsDataAreaVisible(DataPage.曲线图))
            {
                chartBoard?.Sync(SizeItems());
                // 内容页懒创建，只靠数据到达的脏标记可能一直黑屏；可见时每拍补一次重绘
                chartBoard?.RepaintCurrent();
            }
            // 缺陷图片页：句柄/尺寸晚就绪时补建显示对象；标题由 Displayed 事件即时更新，不轮询
            if (IsDataAreaVisible(DataPage.缺陷图片)) EnsureNgDisplayWindows();

            ConsumeDetailPanels();
            CheckCameraDisplayHealth();
        }

        /// <summary>
        /// 5 路主画面出图监控：自动模式 Running 时，某路超过阈值没有新画面就写日志。
        /// 原因按连接 → 采集 → 帧计数 → 流程投递逐层判断，便于现场直接定位。
        /// 显示线程只写 int/long 数组，界面线程按 500ms 节拍读取，误差不超过一个节拍。
        /// </summary>
        private void CheckCameraDisplayHealth()
        {
            if (displayUnits.Length < MainViewCount) return;
            // 仅自动模式；仿真下正常出图，不纳入监控
            if (Project.Instance.Is_simulation) return;

            MetalRunState state = VM.Server != null && VM.Server.RunControl != null
                ? VM.Server.RunControl.State
                : MetalRunState.Idle;

            int now = Environment.TickCount;
            if (state != MetalRunState.Running)
            {
                _monitorState = state;
                return;
            }

            if (_monitorState != MetalRunState.Running) BeginDisplayMonitor(now);

            for (int i = 0; i < MainViewCount; i++)
            {
                CameraDev dev = Service_Camera.Get_CameraDev(i);
                long grab = dev != null && dev.Camera != null ? dev.Camera.GrabCount : -1;
                if (grab != _lastGrabCount[i])
                {
                    _lastGrabCount[i] = grab;
                    _lastGrabTick[i] = now;
                }

                int silent = unchecked(now - _lastDisplayTick[i]);
                if (!_displayAlarm[i])
                {
                    if (silent <= DisplayStallMs) continue;
                    // 首片给宽限：冷启动拼图/流程预热晚于阈值属于正常
                    if (unchecked(now - _runningStartTick) < FirstFrameGraceMs) continue;

                    string reason = ResolveNoDisplayReason(i, dev, now);
                    _displayAlarm[i] = true;
                    AppLog.Warn("[画面监控] " + MainViewNames[i] + "(" + Service_Camera.GetCam_Name(i) +
                        ") " + (silent / 1000.0).ToString("F1") + "s 无画面更新，原因：" + reason);
                }
                else if (silent <= DisplayStallMs)
                {
                    _displayAlarm[i] = false;
                    AppLog.Warn("[画面监控] " + MainViewNames[i] + "(" + Service_Camera.GetCam_Name(i) + ") 画面恢复");
                }
            }
        }

        /// <summary>进入 Running 时重置基准：首片给宽限，避免冷启动预热误报。</summary>
        private void BeginDisplayMonitor(int now)
        {
            _monitorState = MetalRunState.Running;
            _runningStartTick = now;
            for (int i = 0; i < MainViewCount; i++)
            {
                _lastDisplayTick[i] = now;
                _lastGrabTick[i] = now;
                CameraDev dev = Service_Camera.Get_CameraDev(i);
                _lastGrabCount[i] = dev != null && dev.Camera != null ? dev.Camera.GrabCount : -1;
                _displayAlarm[i] = false;
            }
        }

        private string ResolveNoDisplayReason(int camIndex, CameraDev dev, int now)
        {
            if (dev == null || dev.Camera == null || !dev.ConnStatus) return "相机未连接";
            if (!dev.Camera.IsCameraStatue) return "相机未在采集";
            if (unchecked(now - _lastGrabTick[camIndex]) > DisplayStallMs) return "相机无新帧（无触发）";
            return "流程已收帧但未交付画面";
        }

        /// <summary>
        /// 明细面板按页签分流。不显示的那一页同样要把队列取空：
        /// 只是不渲染，否则展开那一刻几百行一起插进 ListView，正好卡在要看的时机。
        /// </summary>
        private void ConsumeDetailPanels()
        {
            bool renderDefect = IsDataAreaVisible(DataPage.缺陷过程数据);
            Consume(dpUpEaDefect, VM.Data.UpCamDefectShowQueue, VM.Data.Station1_DefectTitle, renderDefect);
            Consume(dpDownEaDefect, VM.Data.DownCamDefectShowQueue, VM.Data.Station1_DefectTitle, renderDefect);
            Consume(dpDefectSend, VM.Data.Station1_SendShowQueue, VM.Data.Station1_CamSendTitle, renderDefect);

            bool renderSize = IsDataAreaVisible(DataPage.极片过程数据);
            Consume(dpSizeResult, VM.Data.Station3_SizeShowQueue, VM.Data.Station3_Title_Size, renderSize);
            Consume(dpSizeDefect, VM.Data.Station3_DefectShowQueue, VM.Data.Station3_DefectTitle, renderSize);
            Consume(dpSizeSend, VM.Data.Station3_SendShowQueue, VM.Data.Station3_CamSendTitle, renderSize);
        }

        /// <summary>render=false 时只出队丢弃——数据本身在 Model 的累计字典里，不看这一行不会丢数。</summary>
        private static void Consume(DynamicGridView panel, QueuePackage<List<RowData>> queue,
                                    List<string> titles, bool render)
        {
            if (panel == null || queue == null) return;

            string[] titleArray = titles.ToArray();
            while (queue.Count > 0)
            {
                List<RowData> row = queue.Dequeue();
                if (render) NDataPanelViewModel.Add(panel, titleArray, row.ToArray());
            }
        }


        #endregion

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (viewTimer != null)
                {
                    viewTimer.Stop();
                    viewTimer.Dispose();
                    viewTimer = null;
                }

                // 解除 Server 对已释放界面的引用，并释放仿真显示单槽。
                if (VM != null && VM.Server != null && VM.Server.thd_ImageShowAndSave != null)
                {
                    VM.Server.thd_ImageShowAndSave.PerformWork -= ImageShowAndSave;
                }

                CamDisplayUnit[] snapshot = displayUnits;
                if (snapshot != null)
                {
                    foreach (CamDisplayUnit unit in snapshot)
                    {
                        if (unit == null) continue;
                        if (unit.Main != null) unit.Main.DisposeSimulation();
                        if (unit.Ea != null) unit.Ea.DisposeSimulation();
                    }
                }

                // NG 显示对象不属于本类（ShowWindowInfo 归流水线），这里只退订并释放保留副本
                for (int cam = 0; cam < NgStations; cam++)
                {
                    for (int slot = 0; slot < NgSlotsPerStation; slot++)
                    {
                        NgSlot ng = ngSlots[cam, slot];
                        if (ng?.Display == null) continue;
                        ng.Display.Displayed -= OnNgDisplayed;
                        ng.Display.ReleaseDisplayCopy();
                    }
                }

                if (ngOverlayImage != null)
                {
                    ngOverlayImage.Dispose();
                    ngOverlayImage = null;
                }
                if (ngOverlayForm != null)
                {
                    ngOverlayForm.Dispose();
                    ngOverlayForm = null;
                    ngOverlayWindow = null;
                }
            }

            base.Dispose(disposing);
        }
    }
}
