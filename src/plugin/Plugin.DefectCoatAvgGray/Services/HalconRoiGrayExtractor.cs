using Frame_Core.pluginParams;
using HalconDotNet;
using Plugin.DefectCoatAvgGray.Core.Visualization;
using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Plugin.DefectCoatAvgGray.Services
{
    /// <summary>三维视图平面贴图数据：整幅原图的冻结位图 + 每像素显示灰度（用于平面悬停提示）。</summary>
    public sealed class GrayImagePlane
    {
        public int Width { get; set; }
        public int Height { get; set; }
        /// <summary>整幅原图位图（已 Freeze，可跨线程传递）。</summary>
        public BitmapSource Texture { get; set; }
        /// <summary>行优先显示灰度（byte），用于平面悬停时读取实际像素值。</summary>
        public byte[] Gray { get; set; }
    }

    /// <summary>
    /// 从 HALCON 图像提取检测 ROI 的原始灰度缓冲与整图平面贴图，只供三维灰度统计图使用。
    /// 本类只读外部 HObject，不接管所有权；所有临时对象在 finally 中释放。
    /// </summary>
    public static class HalconRoiGrayExtractor
    {
        /// <summary>
        /// 按 localRoi 裁剪原图并复制为托管灰度数组。
        /// 多通道图像按检测器相同规则转灰度；byte 图直接拷贝，其他数值类型转 real 后拷贝。
        /// 返回 false 时 error 给出可展示的中文原因，不抛异常。
        /// </summary>
        public static bool TryExtract(HObject image, CoatRoiParam localRoi,
            out GrayRoiSource source, out string error)
        {
            source = null;
            error = string.Empty;
            HObject grayTemp = null;
            HObject cropTemp = null;
            HObject realTemp = null;
            try
            {
                if (!HasObject(image))
                {
                    error = "当前无图像";
                    return false;
                }
                if (localRoi == null)
                {
                    error = "检测ROI为空";
                    return false;
                }

                HOperatorSet.GetImageSize(image, out HTuple widthTuple, out HTuple heightTuple);
                int imageWidth = widthTuple.I;
                int imageHeight = heightTuple.I;
                if (imageWidth <= 0 || imageHeight <= 0)
                {
                    error = "图像尺寸无效";
                    return false;
                }

                RoiRect rect = new RoiRect(localRoi.Row1, localRoi.Col1, localRoi.Row2, localRoi.Col2);
                if (!GraySurfaceNormalizer.TryClipRect(imageWidth, imageHeight, rect,
                    out int row1, out int col1, out int row2, out int col2))
                {
                    error = "检测ROI超出图像范围";
                    return false;
                }

                HObject gray = image;
                HOperatorSet.CountChannels(image, out HTuple channels);
                if (channels.I > 1)
                {
                    HOperatorSet.Rgb1ToGray(image, out grayTemp);
                    gray = grayTemp;
                }

                HOperatorSet.CropRectangle1(gray, out cropTemp, row1, col1, row2, col2);
                HOperatorSet.GetImageType(cropTemp, out HTuple typeTuple);
                string pixelType = typeTuple.S;

                HObject pixelSource = cropTemp;
                bool isByte = string.Equals(pixelType, "byte", StringComparison.OrdinalIgnoreCase);
                if (!isByte)
                {
                    HOperatorSet.ConvertImageType(cropTemp, out realTemp, "real");
                    pixelSource = realTemp;
                }

                HOperatorSet.GetImagePointer1(pixelSource, out HTuple pointerTuple, out HTuple _, out HTuple ptrWidth, out HTuple ptrHeight);
                int width = ptrWidth.I;
                int height = ptrHeight.I;
                if (width <= 0 || height <= 0)
                {
                    error = "ROI裁剪结果为空";
                    return false;
                }

                IntPtr pointer = pointerTuple[0].IP;
                byte[] byteValues = isByte ? new byte[width * height] : null;
                float[] grayValues = isByte ? null : new float[width * height];
                if (isByte)
                    Marshal.Copy(pointer, byteValues, 0, byteValues.Length);
                else
                    Marshal.Copy(pointer, grayValues, 0, grayValues.Length);

                source = new GrayRoiSource
                {
                    Row0 = row1,
                    Col0 = col1,
                    Width = width,
                    Height = height,
                    Gray = grayValues,
                    GrayBytes = byteValues
                };
                return true;
            }
            catch (Exception ex)
            {
                source = null;
                error = "读取ROI灰度失败：" + ex.Message;
                return false;
            }
            finally
            {
                // 只释放本方法创建的临时对象，外部传入的 image 永不释放
                realTemp?.Dispose();
                cropTemp?.Dispose();
                grayTemp?.Dispose();
            }
        }

        /// <summary>
        /// 生成整幅原图的平面贴图与显示灰度缓冲；多通道图像优先保留彩色贴图，灰度用于悬停提示，
        /// 非 byte 图像按显示需要转为 byte。只读外部 image，不接管所有权。
        /// </summary>
        public static bool TryCreatePlaneImage(HObject image, out GrayImagePlane plane, out string error)
        {
            plane = null;
            error = string.Empty;
            HObject grayTemp = null;
            HObject grayByteTemp = null;
            HObject rgbByteTemp = null;
            try
            {
                if (!HasObject(image))
                {
                    error = "当前无图像";
                    return false;
                }
                HOperatorSet.GetImageSize(image, out HTuple widthTuple, out HTuple heightTuple);
                int width = widthTuple.I;
                int height = heightTuple.I;
                if (width <= 0 || height <= 0)
                {
                    error = "图像尺寸无效";
                    return false;
                }
                HOperatorSet.CountChannels(image, out HTuple channels);

                HObject gray = image;
                if (channels.I > 1)
                {
                    HOperatorSet.Rgb1ToGray(image, out grayTemp);
                    gray = grayTemp;
                }
                HObject graySrc = gray;
                HOperatorSet.GetImageType(gray, out HTuple grayTypeTuple);
                if (!string.Equals(grayTypeTuple.S, "byte", StringComparison.OrdinalIgnoreCase))
                {
                    HOperatorSet.ConvertImageType(gray, out grayByteTemp, "byte");
                    graySrc = grayByteTemp;
                }
                HOperatorSet.GetImagePointer1(graySrc, out HTuple grayPointerTuple, out HTuple _, out HTuple gwTuple, out HTuple ghTuple);
                int gw = gwTuple.I;
                int gh = ghTuple.I;
                if (gw != width || gh != height)
                {
                    error = "图像尺寸不一致";
                    return false;
                }

                byte[] grayBytes = new byte[width * height];
                byte[] bgra = new byte[width * height * 4];
                IntPtr grayPointer = grayPointerTuple[0].IP;
                bool colorOk = false;

                if (channels.I == 3)
                {
                    HImage colorImage = null;
                    try
                    {
                        HObject rgbSrc = image;
                        HOperatorSet.GetImageType(image, out HTuple imgTypeTuple);
                        if (!string.Equals(imgTypeTuple.S, "byte", StringComparison.OrdinalIgnoreCase))
                        {
                            HOperatorSet.ConvertImageType(image, out rgbByteTemp, "byte");
                            rgbSrc = rgbByteTemp;
                        }
                        colorImage = new HImage(rgbSrc);
                        colorImage.GetImagePointer3(out IntPtr red, out IntPtr green, out IntPtr blue,
                            out string _, out int rw, out int rh);
                        if (rw == width && rh == height)
                        {
                            unsafe
                            {
                                byte* gp = (byte*)grayPointer;
                                byte* rp = (byte*)red;
                                byte* gpnt = (byte*)green;
                                byte* bp = (byte*)blue;
                                int count = width * height;
                                for (int i = 0; i < count; i++)
                                {
                                    grayBytes[i] = gp[i];
                                    int p = i * 4;
                                    bgra[p] = bp[i];
                                    bgra[p + 1] = gpnt[i];
                                    bgra[p + 2] = rp[i];
                                    bgra[p + 3] = 255;
                                }
                            }
                            colorOk = true;
                        }
                    }
                    catch
                    {
                        colorOk = false;
                    }
                    finally
                    {
                        colorImage?.Dispose();
                    }
                }

                if (!colorOk)
                {
                    unsafe
                    {
                        byte* gp = (byte*)grayPointer;
                        int count = width * height;
                        for (int i = 0; i < count; i++)
                        {
                            byte v = gp[i];
                            grayBytes[i] = v;
                            int p = i * 4;
                            bgra[p] = v;
                            bgra[p + 1] = v;
                            bgra[p + 2] = v;
                            bgra[p + 3] = 255;
                        }
                    }
                }

                BitmapSource bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, bgra, width * 4);
                bitmap.Freeze();
                plane = new GrayImagePlane { Width = width, Height = height, Texture = bitmap, Gray = grayBytes };
                return true;
            }
            catch (Exception ex)
            {
                plane = null;
                error = "读取原图失败：" + ex.Message;
                return false;
            }
            finally
            {
                rgbByteTemp?.Dispose();
                grayByteTemp?.Dispose();
                grayTemp?.Dispose();
            }
        }

        private static bool HasObject(HObject obj)
        {
            if (obj == null || !obj.IsInitialized()) return false;
            try
            {
                HOperatorSet.CountObj(obj, out HTuple count);
                return count.I > 0;
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>
    /// 按 ROI 灰度与归一化高度生成山丘贴图：用 CLAHE 增强灰度作底图，
    /// 零高度保持中性底图、高度越大色带越明显，均匀区不会被色带高亮。
    /// 纯计算 + 冻结位图，可在后台线程调用。
    /// </summary>
    public static class TerrainTextureBuilder
    {
        public static BitmapSource Build(GraySurfaceData data, CancellationToken cancellationToken = default(CancellationToken))
        {
            if (data == null || data.SourceWidth <= 0 || data.SourceHeight <= 0
                || (data.SourceGray == null && data.SourceGrayBytes == null))
                return null;
            int sourceWidth = data.SourceWidth;
            int sourceHeight = data.SourceHeight;
            int sourcePixelCount = sourceWidth * sourceHeight;
            if ((data.SourceGray == null || data.SourceGray.Length < sourcePixelCount)
                && (data.SourceGrayBytes == null || data.SourceGrayBytes.Length < sourcePixelCount))
                return null;
            int gw = Math.Max(1, data.GridWidth);
            int gh = Math.Max(1, data.GridHeight);

            byte[] enhancedGray = null;
            int w;
            int h;
            if (data.SourceEnhancedGray != null
                && data.EnhancedWidth > 0 && data.EnhancedHeight > 0
                && data.SourceEnhancedGray.Length >= data.EnhancedWidth * data.EnhancedHeight)
            {
                enhancedGray = data.SourceEnhancedGray;
                w = data.EnhancedWidth;
                h = data.EnhancedHeight;
            }
            else
            {
                // 兜底直接按源灰度缩放贴图，限制最大边避免超大位图
                const int maxTextureSize = 1024;
                int maxSide = Math.Max(sourceWidth, sourceHeight);
                if (maxSide > maxTextureSize)
                {
                    double factor = maxTextureSize / (double)maxSide;
                    w = Math.Max(1, (int)Math.Round(sourceWidth * factor));
                    h = Math.Max(1, (int)Math.Round(sourceHeight * factor));
                }
                else
                {
                    w = sourceWidth;
                    h = sourceHeight;
                }
            }

            byte[] bgra = new byte[w * h * 4];
            const double maxTint = 0.78;
            for (int row = 0; row < h; row++)
            {
                if ((row & 15) == 0) cancellationToken.ThrowIfCancellationRequested();
                int gy = Math.Min(gh - 1, row * gh / h);
                int rowOffset = row * w;
                int sourceRow = enhancedGray != null
                    ? row
                    : Math.Min(sourceHeight - 1, (int)((row + 0.5) * sourceHeight / h));
                for (int col = 0; col < w; col++)
                {
                    int idx = rowOffset + col;
                    int gx = Math.Min(gw - 1, col * gw / w);
                    byte r;
                    byte g;
                    byte b;
                    if (gx < data.Masked.GetLength(1) && gy < data.Masked.GetLength(0) && data.Masked[gy, gx])
                    {
                        r = 140;
                        g = 140;
                        b = 148;
                    }
                    else
                    {
                        double z = gx < data.Heights.GetLength(1) && gy < data.Heights.GetLength(0) ? data.Heights[gy, gx] : 0;
                        double t = (z + 1.0) * 0.5;
                        if (t < 0) t = 0;
                        if (t > 1) t = 1;
                        GraySurfacePalette.Sample(t, out byte cr, out byte cg, out byte cb);
                        double gray;
                        if (enhancedGray != null)
                        {
                            gray = enhancedGray[idx];
                        }
                        else
                        {
                            int sourceCol = Math.Min(sourceWidth - 1, (int)((col + 0.5) * sourceWidth / w));
                            int sourceIdx = sourceRow * sourceWidth + sourceCol;
                            gray = data.SourceGrayBytes != null && sourceIdx < data.SourceGrayBytes.Length
                                ? data.SourceGrayBytes[sourceIdx]
                                : (data.SourceGray != null && sourceIdx < data.SourceGray.Length ? data.SourceGray[sourceIdx] : 0);
                        }
                        if (double.IsNaN(gray) || double.IsInfinity(gray)) gray = 0;
                        if (gray < 0) gray = 0;
                        if (gray > 255) gray = 255;
                        // 零高度不叠色带，仅缺陷/边缘随幅值逐渐着色
                        double tint = maxTint * Math.Min(1.0, Math.Abs(z) / 0.25);
                        r = (byte)Math.Round(cr * tint + gray * (1.0 - tint));
                        g = (byte)Math.Round(cg * tint + gray * (1.0 - tint));
                        b = (byte)Math.Round(cb * tint + gray * (1.0 - tint));
                    }
                    int p = idx * 4;
                    bgra[p] = b;
                    bgra[p + 1] = g;
                    bgra[p + 2] = r;
                    bgra[p + 3] = 255;
                }
            }
            BitmapSource bitmap = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, bgra, w * 4);
            bitmap.Freeze();
            return bitmap;
        }
    }
}
