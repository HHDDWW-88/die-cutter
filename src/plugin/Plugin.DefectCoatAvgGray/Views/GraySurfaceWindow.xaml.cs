using Plugin.DefectCoatAvgGray.Core.Visualization;
using Plugin.DefectCoatAvgGray.Services;
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Threading;

namespace Plugin.DefectCoatAvgGray.Views
{
    /// <summary>
    /// 三维灰度分布统计窗口。
    /// 平面为整幅原图贴图，ROI 内按归一化灰度起伏生成彩色山丘，缺陷点以紫红圆环标注；只负责 WPF 3D 渲染、相机交互和像素拾取提示。
    /// </summary>
    public partial class GraySurfaceWindow : Window
    {
        /// <summary>归一化高度 [-1,1] 映射到的世界 Z 半幅占图像最大边长的比例。</summary>
        private const double HeightAmplitudeRatio = 0.06;
        /// <summary>默认网格最大边格数。</summary>
        private const int DefaultGridSize = 128;

        private enum DragMode
        {
            None,
            Orbit,
            Pan
        }

        private readonly PerspectiveCamera camera = new PerspectiveCamera();
        private readonly ModelVisual3D lightsVisual = new ModelVisual3D();
        private readonly ModelVisual3D sceneVisual = new ModelVisual3D();
        private readonly Model3DGroup sceneGroup = new Model3DGroup();
        private readonly BitmapSource colorMapBitmap;
        private readonly Material frameMaterial;
        private readonly Material maskedMaterial;
        private readonly Material originMaterial;
        private readonly Material endMaterial;
        private readonly Material defectMaterial;

        private GeometryModel3D planeModel;
        private GeometryModel3D terrainModel;
        private GeometryModel3D maskedModel;
        private GeometryModel3D defectMarkerModel;
        private GraySurfaceData data;
        private GrayImagePlane planeImage;
        private float[,] displayHeights;
        private IList<GraySurfaceDefect> defectMarkers;
        private readonly List<DefectMarkerRange> defectRanges = new List<DefectMarkerRange>();

        /// <summary>当前选择的网格最大边格数，供控制器传给曲面聚合。</summary>
        public int MaxGridSize
        {
            get
            {
                ComboBoxItem item = GridSizeCombo == null ? null : GridSizeCombo.SelectedItem as ComboBoxItem;
                int value;
                if (item != null && int.TryParse(item.Content as string, out value) && value >= 2)
                    return value;
                return DefaultGridSize;
            }
        }

        /// <summary>网格下拉切换通知，由控制器据此按新网格重新聚合曲面。</summary>
        public event Action GridSizeChanged;

        private struct DefectMarkerRange
        {
            public int Start;
            public int End;
            public GraySurfaceDefect Defect;
        }

        private int imageWidth;
        private int imageHeight;
        private double heightAmp = 1.0;

        private double yawDeg = 25;
        private double pitchDeg = 35;
        private double distance = 4.2;
        private Point3D target = new Point3D(0, 0, 0);

        private DragMode dragMode = DragMode.None;
        private Point lastMousePos;

        private readonly DispatcherTimer tooltipTimer;
        private Point pendingViewportPos;
        private Point pendingHostPos;

        public GraySurfaceWindow()
        {
            // 令牌字典必须挂在窗口自身：本应用没有 WPF Application 对象，缺这一步 DynamicResource 会静默回退
            Frame_UI.Wpf.ThemeScope.Ensure(this);
            InitializeComponent();
            colorMapBitmap = BuildColorMapBitmap();
            // 3D 画布背景、轴色、屏蔽灰、光照与色带属于数据可视化固定语义色，不随界面主题变化
            SolidColorBrush canvasBrush = new SolidColorBrush(Color.FromRgb(14, 20, 28));
            canvasBrush.Freeze();
            SurfaceHost.Background = canvasBrush;
            // 占位提示直接显示在固定深色 3D 画布上，颜色不能跟随浅色主题的深色文字令牌，否则与背景同色看不清
            SolidColorBrush placeholderForeground = new SolidColorBrush(Color.FromRgb(232, 240, 248));
            placeholderForeground.Freeze();
            SolidColorBrush placeholderBackground = new SolidColorBrush(Color.FromArgb(200, 16, 24, 36));
            placeholderBackground.Freeze();
            PlaceholderText.Foreground = placeholderForeground;
            PlaceholderText.Background = placeholderBackground;
            PlaceholderText.Padding = new Thickness(14, 8, 14, 8);
            frameMaterial = FreezeMaterial(new EmissiveMaterial(new SolidColorBrush(Color.FromRgb(90, 170, 210))));
            maskedMaterial = FreezeMaterial(new EmissiveMaterial(new SolidColorBrush(Color.FromRgb(140, 140, 148))));
            originMaterial = FreezeMaterial(new EmissiveMaterial(new SolidColorBrush(Color.FromRgb(40, 230, 120))));
            endMaterial = FreezeMaterial(new EmissiveMaterial(new SolidColorBrush(Color.FromRgb(255, 150, 50))));
            defectMaterial = FreezeMaterial(new EmissiveMaterial(new SolidColorBrush(Color.FromRgb(255, 0, 220))));
            ColorBarImage.Source = colorMapBitmap;
            GridSizeCombo.SelectionChanged += OnGridSizeChanged;
            DefectMarkerCheck.Checked += OnDefectMarkerChanged;
            DefectMarkerCheck.Unchecked += OnDefectMarkerChanged;
            tooltipTimer = new DispatcherTimer(DispatcherPriority.Input);
            tooltipTimer.Interval = TimeSpan.FromMilliseconds(40);
            tooltipTimer.Tick += OnTooltipTimerTick;
            Closed += OnWindowClosed;
            SetupScene();
            UpdateCamera();
            ShowMessage("无图像或ROI无效");
        }

        /// <summary>
        /// 更新显示数据并重建平面贴图、山丘网格与 HUD；无图像时显示占位提示。
        /// </summary>
        public void SetData(GraySurfaceData surfaceData, GrayImagePlane imagePlane, BitmapSource terrainTexture = null,
            IList<GraySurfaceDefect> defects = null)
        {
            HideTooltip();
            if (imagePlane == null || imagePlane.Texture == null || imagePlane.Width <= 0 || imagePlane.Height <= 0)
            {
                ShowMessage("当前无图像");
                return;
            }

            bool imageChanged = planeImage == null
                || imageWidth != imagePlane.Width || imageHeight != imagePlane.Height
                || !ReferenceEquals(planeImage, imagePlane);
            planeImage = imagePlane;
            imageWidth = imagePlane.Width;
            imageHeight = imagePlane.Height;
            heightAmp = Math.Max(1.0, Math.Max(imageWidth, imageHeight) * HeightAmplitudeRatio);
            data = surfaceData;
            defectMarkers = defects ?? new List<GraySurfaceDefect>();

            sceneGroup.Children.Clear();
            planeModel = null;
            terrainModel = null;
            maskedModel = null;
            defectMarkerModel = null;
            defectRanges.Clear();
            BuildDisplayHeights();

            bool validSurface = data != null && !data.IsEmpty;
            bool hasGrid = validSurface && data.GridWidth >= 2 && data.GridHeight >= 2;
            double hx0 = 0, hx1 = 0, hy0 = 0, hy1 = 0;
            bool hasTerrain = hasGrid;
            if (hasTerrain)
            {
                hx0 = WorldX(0);
                hx1 = WorldX(data.GridWidth - 1);
                hy0 = WorldY(data.GridHeight - 1);
                hy1 = WorldY(0);
                if (hx1 <= hx0 || hy1 <= hy0) hasTerrain = false;
            }

            // 有山丘时在平面 ROI 范围开洞，让负向偏差也能从平面下方看到；无效时显示完整原图平面
            BuildPlane(hasTerrain, hx0, hx1, hy0, hy1);
            BuildPlaneFrame();
            BuildCornerMarkers();
            if (hasTerrain) BuildTerrain(terrainTexture);
            if (validSurface) BuildMaskOverlay();
            BuildDefectMarkers();

            if (imageChanged) ResetCamera(); else UpdateCamera();

            if (!hasGrid)
            {
                PlaceholderText.Text = data == null
                    ? "无图像或ROI无效"
                    : (data.IsEmpty ? "ROI无效或全部被屏蔽" : "ROI宽度或高度不足2像素，无法生成曲面");
                PlaceholderText.Visibility = Visibility.Visible;
                InfoText.Text = "ROI: --";
                StatsText.Text = "灰度统计: --";
                MaskLegendText.Text = "屏蔽区域: 灰色置平";
                if (CornerLegendText != null) CornerLegendText.Text = "起点/终点: --";
                DefectLegendText.Visibility = Visibility.Collapsed;
                DefectLegendText.Text = "缺陷标注: --";
                return;
            }

            PlaceholderText.Visibility = Visibility.Collapsed;
            InfoText.Text = string.Format("ROI: 行 {0}~{1}  列 {2}~{3}  网格 {4}×{5}  图像 {6}×{7}",
                data.SourceRow0, data.SourceRow0 + data.SourceHeight - 1,
                data.SourceCol0, data.SourceCol0 + data.SourceWidth - 1,
                data.GridWidth, data.GridHeight, imageWidth, imageHeight);
            StatsText.Text = string.Format(
                "局部特征: 暗死区 中位{0}[{1}~{2}] 亮死区 中位{3}[{4}~{5}] σ中位{6} 边缘门限 中位{7}[{8}~{9}] 最大特征 亮+{10} 暗-{11} [原图]{12}",
                FormatMetric(data.FeatureDeadbandLow), FormatMetric(data.FeatureDeadbandLowMin), FormatMetric(data.FeatureDeadbandLowMax),
                FormatMetric(data.FeatureDeadbandHigh), FormatMetric(data.FeatureDeadbandHighMin), FormatMetric(data.FeatureDeadbandHighMax),
                FormatMetric(data.FeatureNoiseSigma),
                FormatMetric(data.FeatureEdgeGate), FormatMetric(data.FeatureEdgeGateMin), FormatMetric(data.FeatureEdgeGateMax),
                FormatMetric(data.MaxPositiveExcess), FormatMetric(data.MaxNegativeExcess),
                data.IsFlat ? "  未检出特征（曲面平整）" : string.Empty);
            MaskLegendText.Text = data.MaskedPixelCount > 0
                ? string.Format("屏蔽像素 {0}  灰色置平（不参与统计）", data.MaskedPixelCount)
                : "屏蔽像素 0";
            UpdateDefectLegend();
            if (CornerLegendText != null)
            {
                CornerLegendText.Text = string.Format(
                    "绿钉=起点 (列0, 行0)  橙钉=终点 (列{0}, 行{1})  尺寸 {2}×{3}",
                    imageWidth - 1, imageHeight - 1, imageWidth, imageHeight);
            }
        }

        /// <summary>按缺陷数量与“缺陷标记”复选框状态刷新缺陷标注图例。</summary>
        private void UpdateDefectLegend()
        {
            if (DefectLegendText == null) return;
            int count = 0;
            if (defectMarkers != null)
                foreach (GraySurfaceDefect item in defectMarkers)
                    if (item != null) count++;
            bool markersVisible = DefectMarkerCheck == null || DefectMarkerCheck.IsChecked == true;
            DefectLegendText.Visibility = Visibility.Visible;
            DefectLegendText.Text = count > 0
                ? (markersVisible
                    ? string.Format("缺陷标注 {0} 个（紫红圆环）", count)
                    : string.Format("缺陷标注 {0} 个（标记已隐藏）", count))
                : "缺陷标注 0 个";
        }

        /// <summary>窗口隐藏时释放大块位图与灰度缓冲，重新显示时由刷新重建。</summary>
        public void ReleaseData()
        {
            ShowMessage("等待刷新...");
        }

        /// <summary>清空场景并显示占位提示文本。</summary>
        public void ShowMessage(string message)
        {
            data = null;
            planeImage = null;
            displayHeights = null;
            planeModel = null;
            terrainModel = null;
            maskedModel = null;
            defectMarkerModel = null;
            defectMarkers = null;
            defectRanges.Clear();
            imageWidth = 0;
            imageHeight = 0;
            heightAmp = 1.0;
            sceneGroup.Children.Clear();
            HideTooltip();
            PlaceholderText.Text = string.IsNullOrWhiteSpace(message) ? "无有效数据" : message;
            PlaceholderText.Visibility = Visibility.Visible;
            InfoText.Text = "ROI: --";
            StatsText.Text = "灰度统计: --";
            MaskLegendText.Text = "屏蔽区域: 灰色置平";
            if (CornerLegendText != null) CornerLegendText.Text = "起点/终点: --";
            if (DefectLegendText != null)
            {
                DefectLegendText.Visibility = Visibility.Collapsed;
                DefectLegendText.Text = "缺陷标注: --";
            }
        }

        private void SetupScene()
        {
            camera.FieldOfView = 45;
            camera.NearPlaneDistance = 0.05;
            camera.FarPlaneDistance = 100;
            SurfaceViewport.Camera = camera;

            Model3DGroup lightGroup = new Model3DGroup();
            lightGroup.Children.Add(new AmbientLight(Color.FromRgb(72, 72, 72)));
            lightGroup.Children.Add(new DirectionalLight(Color.FromRgb(235, 235, 235), new Vector3D(-0.6, -0.9, -1.2)));
            lightGroup.Children.Add(new DirectionalLight(Color.FromRgb(85, 85, 85), new Vector3D(0.8, 0.6, 0.5)));
            lightsVisual.Content = lightGroup;
            SurfaceViewport.Children.Add(lightsVisual);

            sceneVisual.Content = sceneGroup;
            SurfaceViewport.Children.Add(sceneVisual);
        }

        private double WorldX(int gx)
        {
            return data.SourceCol0 + (gx + 0.5) * data.SourceWidth / (double)data.GridWidth - 0.5;
        }

        private double WorldY(int gy)
        {
            double row = data.SourceRow0 + (gy + 0.5) * data.SourceHeight / (double)data.GridHeight - 0.5;
            return (imageHeight - 1) - row;
        }

        private Point PlaneUv(Point3D point)
        {
            double u = (point.X + 0.5) / imageWidth;
            double v = (imageHeight - 0.5 - point.Y) / imageHeight;
            return new Point(Clamp(u, 0, 1), Clamp(v, 0, 1));
        }

        private void BuildPlane(bool withHole, double hx0, double hx1, double hy0, double hy1)
        {
            if (planeImage == null || planeImage.Texture == null) return;
            double xMin = -0.5;
            double xMax = imageWidth - 0.5;
            double yMin = -0.5;
            double yMax = imageHeight - 0.5;
            MeshGeometry3D mesh = new MeshGeometry3D();
            if (!withHole)
            {
                AddTexturedPiece(mesh, xMin, yMin, xMax, yMax);
            }
            else
            {
                // ROI 整块由山丘曲面覆盖，平面只保留 ROI 四周的原图区域
                if (hx0 > xMin) AddTexturedPiece(mesh, xMin, yMin, hx0, yMax);
                if (hx1 < xMax) AddTexturedPiece(mesh, hx1, yMin, xMax, yMax);
                if (hy1 < yMax && hx1 > hx0) AddTexturedPiece(mesh, hx0, hy1, hx1, yMax);
                if (hy0 > yMin && hx1 > hx0) AddTexturedPiece(mesh, hx0, yMin, hx1, hy0);
            }
            if (mesh.Positions.Count == 0) return;
            mesh.Freeze();
            ImageBrush brush = new ImageBrush(planeImage.Texture) { Stretch = Stretch.Fill };
            brush.Freeze();
            EmissiveMaterial material = new EmissiveMaterial(brush);
            material.Freeze();
            planeModel = new GeometryModel3D(mesh, material) { BackMaterial = material };
            planeModel.Freeze();
            sceneGroup.Children.Add(planeModel);
        }

        private void AddTexturedPiece(MeshGeometry3D mesh, double x0, double y0, double x1, double y1)
        {
            if (x1 <= x0 || y1 <= y0) return;
            int baseIndex = mesh.Positions.Count;
            Point3D p0 = new Point3D(x0, y0, 0);
            Point3D p1 = new Point3D(x1, y0, 0);
            Point3D p2 = new Point3D(x1, y1, 0);
            Point3D p3 = new Point3D(x0, y1, 0);
            mesh.Positions.Add(p0);
            mesh.Positions.Add(p1);
            mesh.Positions.Add(p2);
            mesh.Positions.Add(p3);
            mesh.TextureCoordinates.Add(PlaneUv(p0));
            mesh.TextureCoordinates.Add(PlaneUv(p1));
            mesh.TextureCoordinates.Add(PlaneUv(p2));
            mesh.TextureCoordinates.Add(PlaneUv(p3));
            mesh.TriangleIndices.Add(baseIndex);
            mesh.TriangleIndices.Add(baseIndex + 1);
            mesh.TriangleIndices.Add(baseIndex + 2);
            mesh.TriangleIndices.Add(baseIndex);
            mesh.TriangleIndices.Add(baseIndex + 2);
            mesh.TriangleIndices.Add(baseIndex + 3);
        }

        private void BuildPlaneFrame()
        {
            if (imageWidth <= 0 || imageHeight <= 0) return;
            double xMin = -0.5;
            double xMax = imageWidth - 0.5;
            double yMin = -0.5;
            double yMax = imageHeight - 0.5;
            double z = Math.Max(0.02, heightAmp * 0.002);
            double thickness = Math.Max(0.03, Math.Max(imageWidth, imageHeight) * 0.0008);
            MeshGeometry3D mesh = new MeshGeometry3D();
            AddAxisBar(mesh, new Point3D(xMin, yMin, z), new Point3D(xMax, yMin, z), thickness);
            AddAxisBar(mesh, new Point3D(xMin, yMax, z), new Point3D(xMax, yMax, z), thickness);
            AddAxisBar(mesh, new Point3D(xMin, yMin, z), new Point3D(xMin, yMax, z), thickness);
            AddAxisBar(mesh, new Point3D(xMax, yMin, z), new Point3D(xMax, yMax, z), thickness);
            mesh.Freeze();
            GeometryModel3D frame = new GeometryModel3D(mesh, frameMaterial) { BackMaterial = frameMaterial };
            frame.Freeze();
            sceneGroup.Children.Add(frame);
        }

        private void BuildTerrain(BitmapSource terrainTexture)
        {
            int gw = data.GridWidth;
            int gh = data.GridHeight;
            int vertexCount = gw * gh;
            Point3DCollection positions = new Point3DCollection(vertexCount);
            Vector3DCollection normals = new Vector3DCollection(vertexCount);
            PointCollection texCoords = new PointCollection(vertexCount);
            double[] zWorld = new double[vertexCount];
            double xStep = data.SourceWidth / (double)gw;
            double yStep = data.SourceHeight / (double)gh;

            for (int gy = 0; gy < gh; gy++)
            {
                for (int gx = 0; gx < gw; gx++)
                {
                    int index = gy * gw + gx;
                    float[,] heights = displayHeights ?? data.Heights;
                    double zNorm = data.Masked[gy, gx] ? 0.0 : heights[gy, gx];
                    zWorld[index] = zNorm * heightAmp;
                    positions.Add(new Point3D(WorldX(gx), WorldY(gy), zWorld[index]));
                    double u = (gx + 0.5) / gw;
                    double v = (gy + 0.5) / gh;
                    texCoords.Add(new Point(u, v));
                }
            }

            for (int gy = 0; gy < gh; gy++)
            {
                for (int gx = 0; gx < gw; gx++)
                {
                    double zL = zWorld[gy * gw + Math.Max(0, gx - 1)];
                    double zR = zWorld[gy * gw + Math.Min(gw - 1, gx + 1)];
                    double zU = zWorld[Math.Max(0, gy - 1) * gw + gx];
                    double zD = zWorld[Math.Min(gh - 1, gy + 1) * gw + gx];
                    double spanX = (gx > 0 && gx < gw - 1 ? 2.0 : 1.0) * xStep;
                    double spanY = (gy > 0 && gy < gh - 1 ? 2.0 : 1.0) * yStep;
                    double nx = -(zR - zL) / Math.Max(spanX, 1e-6);
                    double ny = -(zU - zD) / Math.Max(spanY, 1e-6);
                    Vector3D normal = new Vector3D(nx, ny, 1);
                    normal.Normalize();
                    normals.Add(normal);
                }
            }

            Int32Collection indices = new Int32Collection();
            for (int gy = 0; gy < gh - 1; gy++)
            {
                for (int gx = 0; gx < gw - 1; gx++)
                {
                    int i00 = gy * gw + gx;
                    int i01 = i00 + 1;
                    int i10 = i00 + gw;
                    int i11 = i10 + 1;
                    indices.Add(i00);
                    indices.Add(i10);
                    indices.Add(i01);
                    indices.Add(i01);
                    indices.Add(i10);
                    indices.Add(i11);
                }
            }
            if (indices.Count == 0) return;

            MeshGeometry3D mesh = new MeshGeometry3D
            {
                Positions = positions,
                Normals = normals,
                TextureCoordinates = texCoords,
                TriangleIndices = indices
            };
            mesh.Freeze();
            BitmapSource surfaceTexture = terrainTexture ?? TerrainTextureBuilder.Build(data);
            if (surfaceTexture == null) surfaceTexture = colorMapBitmap;
            ImageBrush surfaceBrush = new ImageBrush(surfaceTexture) { Stretch = Stretch.Fill };
            surfaceBrush.Freeze();
            DiffuseMaterial diffuse = new DiffuseMaterial(surfaceBrush);
            diffuse.Freeze();
            MaterialGroup materialGroup = new MaterialGroup();
            materialGroup.Children.Add(diffuse);
            SpecularMaterial specular = new SpecularMaterial(new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)), 28);
            specular.Freeze();
            materialGroup.Children.Add(specular);
            materialGroup.Freeze();
            terrainModel = new GeometryModel3D(mesh, materialGroup) { BackMaterial = diffuse };
            terrainModel.Freeze();
            sceneGroup.Children.Add(terrainModel);
        }

        /// <summary>展示高度做 3×3 高斯平滑抑制毛刺，均匀区保持 z=0 平面。</summary>
        private void BuildDisplayHeights()
        {
            displayHeights = null;
            if (data == null || data.IsEmpty || data.IsFlat || data.GridWidth < 2 || data.GridHeight < 2)
                return;
            int gw = data.GridWidth;
            int gh = data.GridHeight;
            float[,] smoothed = new float[gh, gw];
            for (int gy = 0; gy < gh; gy++)
            {
                for (int gx = 0; gx < gw; gx++)
                {
                    if (data.Masked[gy, gx]) continue;
                    double sum = 0;
                    double weightSum = 0;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int ny = gy + dy;
                        if (ny < 0 || ny >= gh) continue;
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = gx + dx;
                            if (nx < 0 || nx >= gw || data.Masked[ny, nx]) continue;
                            double weight = dx == 0 && dy == 0 ? 4.0 : (dx == 0 || dy == 0 ? 2.0 : 1.0);
                            sum += data.Heights[ny, nx] * weight;
                            weightSum += weight;
                        }
                    }
                    smoothed[gy, gx] = weightSum > 0 ? (float)(sum / weightSum) : 0f;
                }
            }
            displayHeights = smoothed;
        }

        private void BuildMaskOverlay()
        {
            if (data == null || data.MaskRects == null || data.MaskRects.Length == 0 || imageWidth <= 0 || imageHeight <= 0)
                return;
            MeshGeometry3D mesh = new MeshGeometry3D();
            double z = Math.Max(0.03, heightAmp * 0.004);
            foreach (RoiRect rect in data.MaskRects)
            {
                int c1 = ClampInt(RoundPixel(rect.Col1), 0, imageWidth - 1);
                int c2 = ClampInt(RoundPixel(rect.Col2), 0, imageWidth - 1);
                int r1 = ClampInt(RoundPixel(rect.Row1), 0, imageHeight - 1);
                int r2 = ClampInt(RoundPixel(rect.Row2), 0, imageHeight - 1);
                if (c1 > c2) { int tmp = c1; c1 = c2; c2 = tmp; }
                if (r1 > r2) { int tmp = r1; r1 = r2; r2 = tmp; }
                double x0 = c1 - 0.5;
                double x1 = c2 + 0.5;
                double yTop = (imageHeight - 1) - r1 + 0.5;
                double yBottom = (imageHeight - 1) - r2 - 0.5;
                AddQuad(mesh, new Point3D(x0, yBottom, z), new Point3D(x1, yBottom, z),
                    new Point3D(x1, yTop, z), new Point3D(x0, yTop, z));
            }
            if (mesh.Positions.Count == 0) return;
            mesh.Freeze();
            maskedModel = new GeometryModel3D(mesh, maskedMaterial) { BackMaterial = maskedMaterial };
            maskedModel.Freeze();
            sceneGroup.Children.Add(maskedModel);
        }

        /// <summary>网格下拉切换时通知控制器按新网格重新聚合曲面。</summary>
        private void OnGridSizeChanged(object sender, SelectionChangedEventArgs e)
        {
            GridSizeChanged?.Invoke();
        }

        /// <summary>“缺陷标记”复选框切换时仅重建缺陷标记网格，不重新计算曲面。</summary>
        private void OnDefectMarkerChanged(object sender, RoutedEventArgs e)
        {
            if (data == null || data.IsEmpty || data.GridWidth < 2 || data.GridHeight < 2) return;
            BuildDefectMarkers();
            UpdateDefectLegend();
        }

        private void BuildCornerMarkers()
        {
            if (imageWidth <= 0 || imageHeight <= 0) return;
            double maxDim = Math.Max(imageWidth, imageHeight);
            double pinHeight = Math.Max(heightAmp * 0.35, maxDim * 0.03);
            double thickness = Math.Max(0.03, maxDim * 0.0015);
            double radius = Math.Max(0.05, maxDim * 0.006);
            Point3D originPoint = new Point3D(0, imageHeight - 1, 0);
            Point3D endPoint = new Point3D(imageWidth - 1, 0, 0);

            MeshGeometry3D originMesh = new MeshGeometry3D();
            AddMarkerPin(originMesh, originPoint, pinHeight, thickness, radius);
            originMesh.Freeze();
            GeometryModel3D originModel = new GeometryModel3D(originMesh, originMaterial) { BackMaterial = originMaterial };
            originModel.Freeze();
            sceneGroup.Children.Add(originModel);

            MeshGeometry3D endMesh = new MeshGeometry3D();
            AddMarkerPin(endMesh, endPoint, pinHeight, thickness, radius);
            endMesh.Freeze();
            GeometryModel3D endModel = new GeometryModel3D(endMesh, endMaterial) { BackMaterial = endMaterial };
            endModel.Freeze();
            sceneGroup.Children.Add(endModel);
        }

        private void BuildDefectMarkers()
        {
            if (defectMarkerModel != null)
            {
                sceneGroup.Children.Remove(defectMarkerModel);
                defectMarkerModel = null;
            }
            defectRanges.Clear();
            if (defectMarkers == null || defectMarkers.Count == 0 || imageWidth <= 0 || imageHeight <= 0)
                return;
            if (DefectMarkerCheck != null && DefectMarkerCheck.IsChecked != true)
                return;
            int markerCount = 0;
            foreach (GraySurfaceDefect item in defectMarkers)
                if (item != null) markerCount++;
            if (markerCount == 0) return;
            // 缺陷密集时按数量自适应缩小圆环，避免相互遮挡
            double densityScale = markerCount > 12 ? Math.Max(0.4, Math.Sqrt(12.0 / markerCount)) : 1.0;
            double maxDim = Math.Max(imageWidth, imageHeight);
            // 圆环只是定位标记：半径上限限制为图像最大边的 2%，避免大缺陷/合并区域的宽高把圆环撑满视图
            double minRadius = Math.Max(maxDim * 0.008, 1.0) * densityScale;
            double maxRadius = Math.Max(minRadius, maxDim * 0.02);
            double zLift = Math.Max(0.05, heightAmp * 0.03);
            MeshGeometry3D mesh = new MeshGeometry3D();
            foreach (GraySurfaceDefect defect in defectMarkers)
            {
                if (defect == null) continue;
                double col = Clamp(defect.Column, 0, imageWidth - 1);
                double row = Clamp(defect.Row, 0, imageHeight - 1);
                double x = col;
                double y = (imageHeight - 1) - row;
                double widthPx = double.IsNaN(defect.WidthPx) || double.IsInfinity(defect.WidthPx) ? 0 : Math.Max(0.0, defect.WidthPx);
                double heightPx = double.IsNaN(defect.HeightPx) || double.IsInfinity(defect.HeightPx) ? 0 : Math.Max(0.0, defect.HeightPx);
                double extent = 0.5 * Math.Max(widthPx, heightPx);
                double radius = Clamp(extent, minRadius, maxRadius);
                double thickness = Math.Max(radius * 0.28, maxDim * 0.0018 * densityScale);
                thickness = Math.Min(thickness, radius * 0.6);
                double dotRadius = Math.Min(Math.Max(thickness * 0.85, radius * 0.18), radius * 0.5);
                int start = mesh.Positions.Count;
                AddDefectRing(mesh, x, y, radius, thickness, zLift);
                AddDefectDot(mesh, x, y, dotRadius, zLift);
                int end = mesh.Positions.Count;
                if (end > start)
                    defectRanges.Add(new DefectMarkerRange { Start = start, End = end, Defect = defect });
            }
            if (mesh.Positions.Count == 0) return;
            mesh.Freeze();
            defectMarkerModel = new GeometryModel3D(mesh, defectMaterial) { BackMaterial = defectMaterial };
            defectMarkerModel.Freeze();
            sceneGroup.Children.Add(defectMarkerModel);
        }

        /// <summary>圆环贴合所在位置的地形高度并抬高固定偏移，避免与山丘穿插。</summary>
        private double DefectSurfaceZ(double worldX, double worldY, double zLift)
        {
            double row = (imageHeight - 1) - worldY;
            double col = worldX;
            return SampleTerrainZNorm(row, col) * heightAmp + zLift;
        }

        private void AddDefectRing(MeshGeometry3D mesh, double centerX, double centerY,
            double radius, double thickness, double zLift)
        {
            const int segments = 24;
            double inner = Math.Max(radius * 0.4, radius - thickness);
            double step = Math.PI * 2.0 / segments;
            for (int i = 0; i < segments; i++)
            {
                double a0 = i * step;
                double a1 = (i + 1) * step;
                Point3D in0 = RingPoint(centerX, centerY, inner, a0, zLift);
                Point3D out0 = RingPoint(centerX, centerY, radius, a0, zLift);
                Point3D out1 = RingPoint(centerX, centerY, radius, a1, zLift);
                Point3D in1 = RingPoint(centerX, centerY, inner, a1, zLift);
                AddQuad(mesh, in0, out0, out1, in1);
            }
        }

        private void AddDefectDot(MeshGeometry3D mesh, double centerX, double centerY,
            double radius, double zLift)
        {
            const int segments = 12;
            Point3D center = new Point3D(centerX, centerY, DefectSurfaceZ(centerX, centerY, zLift));
            double step = Math.PI * 2.0 / segments;
            for (int i = 0; i < segments; i++)
            {
                Point3D p0 = RingPoint(centerX, centerY, radius, i * step, zLift);
                Point3D p1 = RingPoint(centerX, centerY, radius, (i + 1) * step, zLift);
                AddTriangle(mesh, center, p0, p1);
            }
        }

        private Point3D RingPoint(double centerX, double centerY, double radius, double angle, double zLift)
        {
            double x = centerX + Math.Cos(angle) * radius;
            double y = centerY + Math.Sin(angle) * radius;
            return new Point3D(x, y, DefectSurfaceZ(x, y, zLift));
        }

        private double SampleTerrainZNorm(double row, double col)
        {
            if (data == null || data.IsEmpty || data.GridWidth < 2 || data.GridHeight < 2) return 0;
            if (col < data.SourceCol0 || col > data.SourceCol0 + data.SourceWidth - 1
                || row < data.SourceRow0 || row > data.SourceRow0 + data.SourceHeight - 1)
                return 0;
            double gx = (col - data.SourceCol0 + 0.5) * data.GridWidth / data.SourceWidth - 0.5;
            double gy = (row - data.SourceRow0 + 0.5) * data.GridHeight / data.SourceHeight - 0.5;
            int gxi = ClampInt(RoundPixel(gx), 0, data.GridWidth - 1);
            int gyi = ClampInt(RoundPixel(gy), 0, data.GridHeight - 1);
            if (data.Masked[gyi, gxi]) return 0;
            float[,] heights = displayHeights ?? data.Heights;
            return heights[gyi, gxi];
        }

        private static void AddMarkerPin(MeshGeometry3D mesh, Point3D basePoint, double height, double thickness, double radius)
        {
            Point3D top = new Point3D(basePoint.X, basePoint.Y, basePoint.Z + height);
            AddAxisBar(mesh, basePoint, top, thickness);
            Point3D tipTop = new Point3D(top.X, top.Y, top.Z + radius * 1.6);
            Point3D tipBottom = new Point3D(top.X, top.Y, top.Z - radius * 0.6);
            Point3D east = new Point3D(top.X + radius, top.Y, top.Z);
            Point3D west = new Point3D(top.X - radius, top.Y, top.Z);
            Point3D north = new Point3D(top.X, top.Y + radius, top.Z);
            Point3D south = new Point3D(top.X, top.Y - radius, top.Z);
            AddTriangle(mesh, tipTop, north, east);
            AddTriangle(mesh, tipTop, east, south);
            AddTriangle(mesh, tipTop, south, west);
            AddTriangle(mesh, tipTop, west, north);
            AddTriangle(mesh, tipBottom, east, north);
            AddTriangle(mesh, tipBottom, south, east);
            AddTriangle(mesh, tipBottom, west, south);
            AddTriangle(mesh, tipBottom, north, west);
        }

        private static void AddTriangle(MeshGeometry3D mesh, Point3D a, Point3D b, Point3D c)
        {
            int baseIndex = mesh.Positions.Count;
            mesh.Positions.Add(a);
            mesh.Positions.Add(b);
            mesh.Positions.Add(c);
            mesh.TriangleIndices.Add(baseIndex);
            mesh.TriangleIndices.Add(baseIndex + 1);
            mesh.TriangleIndices.Add(baseIndex + 2);
        }

        private GraySurfaceDefect FindDefectForHit(RayMeshGeometry3DHitTestResult hit)
        {
            int vertexIndex = Math.Min(hit.VertexIndex1, Math.Min(hit.VertexIndex2, hit.VertexIndex3));
            for (int i = 0; i < defectRanges.Count; i++)
            {
                DefectMarkerRange range = defectRanges[i];
                if (vertexIndex >= range.Start && vertexIndex < range.End) return range.Defect;
            }
            return defectRanges.Count > 0 ? defectRanges[0].Defect : null;
        }

        private static void AddAxisBar(MeshGeometry3D mesh, Point3D start, Point3D end, double thickness)
        {
            Vector3D dir = end - start;
            if (dir.Length < 1e-9) return;
            dir.Normalize();
            Vector3D reference = Math.Abs(dir.Z) > 0.9 ? new Vector3D(1, 0, 0) : new Vector3D(0, 0, 1);
            Vector3D side1 = Vector3D.CrossProduct(dir, reference);
            side1.Normalize();
            side1 *= thickness;
            Vector3D side2 = Vector3D.CrossProduct(dir, side1);
            side2.Normalize();
            side2 *= thickness;
            AddQuad(mesh, start - side1, start + side1, end + side1, end - side1);
            AddQuad(mesh, start - side2, start + side2, end + side2, end - side2);
        }

        private static void AddQuad(MeshGeometry3D mesh, Point3D p0, Point3D p1, Point3D p2, Point3D p3)
        {
            int baseIndex = mesh.Positions.Count;
            mesh.Positions.Add(p0);
            mesh.Positions.Add(p1);
            mesh.Positions.Add(p2);
            mesh.Positions.Add(p3);
            mesh.TriangleIndices.Add(baseIndex);
            mesh.TriangleIndices.Add(baseIndex + 1);
            mesh.TriangleIndices.Add(baseIndex + 2);
            mesh.TriangleIndices.Add(baseIndex);
            mesh.TriangleIndices.Add(baseIndex + 2);
            mesh.TriangleIndices.Add(baseIndex + 3);
        }

        private static Material FreezeMaterial(Material material)
        {
            material.Freeze();
            return material;
        }

        private static BitmapSource BuildColorMapBitmap()
        {
            const int size = 256;
            byte[] pixels = new byte[size * 4];
            for (int i = 0; i < size; i++)
            {
                double t = i / (double)(size - 1);
                GraySurfacePalette.Sample(t, out byte r, out byte g, out byte b);
                pixels[i * 4] = b;
                pixels[i * 4 + 1] = g;
                pixels[i * 4 + 2] = r;
                pixels[i * 4 + 3] = 255;
            }
            BitmapSource bitmap = BitmapSource.Create(size, 1, 96, 96, PixelFormats.Bgra32, null, pixels, size * 4);
            bitmap.Freeze();
            return bitmap;
        }

        private void UpdateCamera()
        {
            double yawRad = yawDeg * Math.PI / 180.0;
            double pitchRad = pitchDeg * Math.PI / 180.0;
            double cosPitch = Math.Cos(pitchRad);
            Point3D position = new Point3D(
                target.X + distance * cosPitch * Math.Sin(yawRad),
                target.Y - distance * cosPitch * Math.Cos(yawRad),
                target.Z + distance * Math.Sin(pitchRad));
            camera.Position = position;
            Vector3D look = target - position;
            look.Normalize();
            camera.LookDirection = look;
            camera.UpDirection = new Vector3D(0, 0, 1);
            camera.NearPlaneDistance = Math.Max(0.01, distance * 0.002);
            camera.FarPlaneDistance = Math.Max(100.0, distance * 50 + Math.Max(imageWidth, imageHeight) * 4);
        }

        private void ResetCamera()
        {
            yawDeg = 25;
            pitchDeg = 35;
            double maxDim = Math.Max(1, Math.Max(imageWidth, imageHeight));
            distance = maxDim * 1.25;
            target = new Point3D(imageWidth * 0.5, imageHeight * 0.5, heightAmp * 0.25);
            UpdateCamera();
        }

        private void OnSurfaceMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left && e.ClickCount == 2)
            {
                ResetCamera();
                e.Handled = true;
                return;
            }
            if (e.ChangedButton == MouseButton.Left)
                dragMode = DragMode.Orbit;
            else if (e.ChangedButton == MouseButton.Right || e.ChangedButton == MouseButton.Middle)
                dragMode = DragMode.Pan;
            else
                return;

            lastMousePos = e.GetPosition(SurfaceHost);
            HideTooltip();
            SurfaceHost.CaptureMouse();
            e.Handled = true;
        }

        private void OnSurfaceMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (dragMode == DragMode.None) return;
            if (dragMode == DragMode.Orbit && e.ChangedButton != MouseButton.Left) return;
            if (dragMode == DragMode.Pan && e.ChangedButton != MouseButton.Right && e.ChangedButton != MouseButton.Middle) return;
            dragMode = DragMode.None;
            if (SurfaceHost.IsMouseCaptured) SurfaceHost.ReleaseMouseCapture();
            e.Handled = true;
        }

        private void OnSurfaceMouseMove(object sender, MouseEventArgs e)
        {
            Point hostPos = e.GetPosition(SurfaceHost);
            if (dragMode != DragMode.None)
            {
                double dx = hostPos.X - lastMousePos.X;
                double dy = hostPos.Y - lastMousePos.Y;
                lastMousePos = hostPos;
                if (dragMode == DragMode.Orbit)
                {
                    // 拖拽方向与模型移动方向一致：右拖模型随右移、下拖模型随下移
                    yawDeg -= dx * 0.4;
                    pitchDeg = Clamp(pitchDeg + dy * 0.4, -89, 89);
                    UpdateCamera();
                }
                else
                {
                    Vector3D forward = camera.LookDirection;
                    forward.Normalize();
                    Vector3D right = Vector3D.CrossProduct(forward, new Vector3D(0, 0, 1));
                    if (right.Length < 1e-6) right = new Vector3D(1, 0, 0);
                    right.Normalize();
                    Vector3D up = Vector3D.CrossProduct(right, forward);
                    up.Normalize();
                    double factor = distance * 0.0018;
                    Vector3D move = -right * dx * factor + up * dy * factor;
                    target = new Point3D(target.X + move.X, target.Y + move.Y, target.Z + move.Z);
                    UpdateCamera();
                }
                return;
            }

            // 悬停拾取按 40ms 节流合并，避免连续 MouseMove 频繁射线求交与布局测量
            pendingViewportPos = e.GetPosition(SurfaceViewport);
            pendingHostPos = hostPos;
            if (!tooltipTimer.IsEnabled)
                tooltipTimer.Start();
        }

        private void OnSurfaceMouseWheel(object sender, MouseWheelEventArgs e)
        {
            double maxDim = Math.Max(1, Math.Max(imageWidth, imageHeight));
            double factor = e.Delta > 0 ? 0.78 : 1.28;
            distance = Clamp(distance * factor, 0.25, maxDim * 20.0);
            UpdateCamera();
            HideTooltip();
            e.Handled = true;
        }

        private void OnSurfaceMouseLeave(object sender, MouseEventArgs e)
        {
            if (dragMode == DragMode.None) HideTooltip();
        }

        private void OnSurfaceLostMouseCapture(object sender, MouseEventArgs e)
        {
            dragMode = DragMode.None;
        }

        private void OnTooltipTimerTick(object sender, EventArgs e)
        {
            tooltipTimer.Stop();
            if (dragMode != DragMode.None || !IsVisible) return;
            UpdateTooltip(pendingViewportPos, pendingHostPos);
        }

        private void OnWindowClosed(object sender, EventArgs e)
        {
            tooltipTimer.Stop();
        }

        private void UpdateTooltip(Point viewportPos, Point hostPos)
        {
            if (data == null && planeImage == null)
            {
                HideTooltip();
                return;
            }
            if (planeModel == null && terrainModel == null && maskedModel == null && defectMarkerModel == null)
            {
                HideTooltip();
                return;
            }

            RayMeshGeometry3DHitTestResult bestHit = null;
            VisualTreeHelper.HitTest(SurfaceViewport, null, result =>
            {
                RayMeshGeometry3DHitTestResult ray = result as RayMeshGeometry3DHitTestResult;
                if (ray != null && (ReferenceEquals(ray.ModelHit, planeModel)
                    || ReferenceEquals(ray.ModelHit, terrainModel)
                    || ReferenceEquals(ray.ModelHit, maskedModel)
                    || ReferenceEquals(ray.ModelHit, defectMarkerModel)))
                {
                    if (bestHit == null || ray.DistanceToRayOrigin < bestHit.DistanceToRayOrigin)
                        bestHit = ray;
                }
                return HitTestResultBehavior.Continue;
            }, new PointHitTestParameters(viewportPos));

            if (bestHit == null)
            {
                HideTooltip();
                return;
            }

            Point3D hitPoint = bestHit.PointHit;
            string text = null;
            if (ReferenceEquals(bestHit.ModelHit, defectMarkerModel))
            {
                GraySurfaceDefect defect = FindDefectForHit(bestHit);
                if (defect != null)
                {
                    string className = string.IsNullOrWhiteSpace(defect.ClassName) ? "未分类" : defect.ClassName;
                    text = string.Format("缺陷 #{0} {1}  行 {2:0.#} 列 {3:0.#}", defect.Index, className, defect.Row, defect.Column);
                }
            }
            else if (ReferenceEquals(bestHit.ModelHit, maskedModel))
            {
                int col = ClampInt((int)Math.Floor(hitPoint.X + 0.5), 0, imageWidth - 1);
                int row = ClampInt((int)Math.Floor((imageHeight - 1) - hitPoint.Y + 0.5), 0, imageHeight - 1);
                text = string.Format("行 {0}  列 {1}  屏蔽区域（置平）", row, col);
            }
            else if (ReferenceEquals(bestHit.ModelHit, terrainModel) && data != null && !data.IsEmpty)
            {
                double gx = (hitPoint.X - data.SourceCol0 + 0.5) * data.GridWidth / (double)data.SourceWidth - 0.5;
                double gy = (imageHeight - 0.5 - data.SourceRow0 - hitPoint.Y) * data.GridHeight / (double)data.SourceHeight - 0.5;
                if (data.TryGetPixelAtGridFraction(gx, gy, out int row, out int col,
                    out double gray, out bool masked, out double z))
                {
                    if (masked)
                    {
                        text = string.Format("行 {0}  列 {1}  屏蔽区域（置平）", row, col);
                    }
                    else if (data.TryGetFeatureInfoAt(row, col, out double rawFeature, out double localZ,
                        out GrayLocalParams local))
                    {
                        string featureText = rawFeature > 0
                            ? "亮特征 +" + FormatMetric(rawFeature)
                            : (rawFeature < 0 ? "暗特征 -" + FormatMetric(-rawFeature) : "无明显特征");
                        text = string.Format(
                            "行 {0}  列 {1}  灰度 {2}  {3}  局部高度 z={4}  局部死区 -{5}/+{6}  σ={7}",
                            row, col, FormatMetric(gray), featureText, FormatMetric(localZ),
                            FormatMetric(local.DeadbandLow), FormatMetric(local.DeadbandHigh),
                            FormatMetric(local.Sigma));
                    }
                    else
                    {
                        text = string.Format("行 {0}  列 {1}  屏蔽/无效区域", row, col);
                    }
                }
            }
            else if (ReferenceEquals(bestHit.ModelHit, planeModel) && planeImage != null && planeImage.Gray != null)
            {
                int col = (int)Math.Floor(hitPoint.X + 0.5);
                int row = (int)Math.Floor((imageHeight - 1) - hitPoint.Y + 0.5);
                if (col >= 0 && col < imageWidth && row >= 0 && row < imageHeight)
                {
                    int index = row * imageWidth + col;
                    if (index >= 0 && index < planeImage.Gray.Length)
                        text = string.Format("行 {0}  列 {1}  原图灰度 {2}", row, col, planeImage.Gray[index]);
                }
            }

            if (string.IsNullOrEmpty(text))
            {
                HideTooltip();
                return;
            }

            TooltipText.Text = text;
            TooltipBorder.Visibility = Visibility.Visible;
            TooltipBorder.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double left = Math.Min(hostPos.X + 14, Math.Max(0, SurfaceHost.ActualWidth - TooltipBorder.DesiredSize.Width - 4));
            double top = Math.Min(hostPos.Y + 14, Math.Max(0, SurfaceHost.ActualHeight - TooltipBorder.DesiredSize.Height - 4));
            TooltipBorder.Margin = new Thickness(left, top, 0, 0);
        }

        private void HideTooltip()
        {
            if (tooltipTimer != null && tooltipTimer.IsEnabled) tooltipTimer.Stop();
            if (TooltipBorder != null)
                TooltipBorder.Visibility = Visibility.Collapsed;
        }

        /// <summary>局部统计数值自适应格式：小量级（非 byte 浮点）使用科学计数，避免显示成 0.0。</summary>
        private static string FormatMetric(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return "0";
            double abs = Math.Abs(value);
            if (abs == 0) return "0";
            if (abs < 0.01) return value.ToString("0.###E+0");
            return value.ToString("0.##");
        }

        private static double Clamp(double value, double min, double max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private static int ClampInt(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private static int RoundPixel(double value)
        {
            if (value <= int.MinValue) return int.MinValue + 1;
            if (value >= int.MaxValue) return int.MaxValue;
            return (int)Math.Round(value, MidpointRounding.AwayFromZero);
        }
    }
}
