using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Serialization;

namespace Frame_Core
{
    public class ImageSaveParamConfig
    {
        private SourceImage_SaveParamer _SourceImageSaveParamer = new SourceImage_SaveParamer();
        public SourceImage_SaveParamer SourceImageSaveParamer
        {
            get => _SourceImageSaveParamer;
            set { _SourceImageSaveParamer = value; }
        }

        private Screenshot_SaveParamer _ScreenshotSaveParamer = new Screenshot_SaveParamer();
        public Screenshot_SaveParamer ScreenshotSaveParamer
        {
            get => _ScreenshotSaveParamer;
            set { _ScreenshotSaveParamer = value; }
        }

        private SourceImage_SaveParamer _EAImageSaveParamer = new SourceImage_SaveParamer();
        public SourceImage_SaveParamer EAImageSaveParamer
        {
            get => _EAImageSaveParamer;
            set { _EAImageSaveParamer = value; }
        }

        private Screenshot_SaveParamer _EAScreenshotSaveParamer = new Screenshot_SaveParamer();
        public Screenshot_SaveParamer EAScreenshotSaveParamer
        {
            get => _EAScreenshotSaveParamer;
            set { _EAScreenshotSaveParamer = value; }
        }

        private BigImage_SaveParamer _BigImageSaveParamer = new BigImage_SaveParamer();
        public BigImage_SaveParamer BigImageSaveParamer
        {
            get => _BigImageSaveParamer;
            set { _BigImageSaveParamer = value; }
        }

        private BigScreenshot_SaveParamer _BigScreenshotSaveParamer = new BigScreenshot_SaveParamer();
        public BigScreenshot_SaveParamer BigScreenshotSaveParamer
        {
            get => _BigScreenshotSaveParamer;
            set { _BigScreenshotSaveParamer = value; }
        }

        private NGImage_SaveParamer _NGImageSaveParamer = new NGImage_SaveParamer();
        public NGImage_SaveParamer NGImageSaveParamer
        {
            get => _NGImageSaveParamer;
            set { _NGImageSaveParamer = value; }
        }

        private Image3D_SaveParamer _Image3DSaveParamer = new Image3D_SaveParamer();
        public Image3D_SaveParamer Image3DSaveParamer
        {
            get => _Image3DSaveParamer;
            set { _Image3DSaveParamer = value; }
        }

        // 旧 JSON 可能没有该节点，getter 必须兜底，避免空引用
        private ImageSamplingConfig _SamplingParamer = new ImageSamplingConfig();
        public ImageSamplingConfig SamplingParamer
        {
            get { return _SamplingParamer ?? (_SamplingParamer = new ImageSamplingConfig()); }
            set { _SamplingParamer = value; }
        }
    }

    public class SourceImage_SaveParamer
    {
        private ImageSaveFormat _imageFormat = ImageSaveFormat.JPEG20;
        private ImageSaveSelect _saveMode = ImageSaveSelect.不保存;
        private bool _isShow = true;

        public ImageSaveFormat ImageFormat
        {
            get { return _imageFormat; }
            set { _imageFormat = value; }
        }

        public ImageSaveSelect SaveMode
        {
            get { return _saveMode; }
            set { _saveMode = value; }
        }

        public bool IsShow
        {
            get { return _isShow; }
            set { _isShow = value; }
        }
    }

    public class Screenshot_SaveParamer 
    {
        private ImageSaveFormat _imageFormat = ImageSaveFormat.JPEG20;
        private ImageSaveSelect _saveMode = ImageSaveSelect.不保存;
        private bool _isHighDefinitionCapture = false;

        public ImageSaveFormat ImageFormat
        {
            get { return _imageFormat; }
            set { _imageFormat = value; }
        }

        public ImageSaveSelect SaveMode
        {
            get { return _saveMode; }
            set { _saveMode = value; }
        }

        public bool IsHighDefinitionCapture
        {
            get { return _isHighDefinitionCapture; }
            set { _isHighDefinitionCapture = value; }
        }
    }

    public class EAImage_SaveParamer
    {
        private ImageSaveFormat _imageFormat = ImageSaveFormat.JPEG20;
        private ImageSaveSelect _saveMode = ImageSaveSelect.不保存;
        private bool _isShow = true;

        public ImageSaveFormat ImageFormat
        {
            get { return _imageFormat; }
            set { _imageFormat = value; }
        }

        public ImageSaveSelect SaveMode
        {
            get { return _saveMode; }
            set { _saveMode = value; }
        }

        public bool IsShow
        {
            get { return _isShow; }
            set { _isShow = value; }
        }
    }

    public class EAScreenshot_SaveParamer
    {
        private ImageSaveFormat _imageFormat = ImageSaveFormat.JPEG20;
        private ImageSaveSelect _saveMode = ImageSaveSelect.不保存;
        private bool _isHighDefinitionCapture = false;

        public ImageSaveFormat ImageFormat
        {
            get { return _imageFormat; }
            set { _imageFormat = value; }
        }

        public ImageSaveSelect SaveMode
        {
            get { return _saveMode; }
            set { _saveMode = value; }
        }

        public bool IsHighDefinitionCapture
        {
            get { return _isHighDefinitionCapture; }
            set { _isHighDefinitionCapture = value; }
        }
    }

    public class BigImage_SaveParamer
    {
        private ImageSaveFormat _imageFormat = ImageSaveFormat.JPEG20;
        private ImageSaveSelect _saveMode = ImageSaveSelect.不保存;
        private bool _isShow = true;

        public ImageSaveFormat ImageFormat
        {
            get { return _imageFormat; }
            set { _imageFormat = value; }
        }

        public ImageSaveSelect SaveMode
        {
            get { return _saveMode; }
            set { _saveMode = value; }
        }

        public bool IsShow
        {
            get { return _isShow; }
            set { _isShow = value; }
        }
    }

    public class BigScreenshot_SaveParamer
    {
        private ImageSaveFormat _imageFormat = ImageSaveFormat.JPEG20;
        private ImageSaveSelect _saveMode = ImageSaveSelect.不保存;
        private bool _isHighDefinitionCapture = false;

        public ImageSaveFormat ImageFormat
        {
            get { return _imageFormat; }
            set { _imageFormat = value; }
        }

        public ImageSaveSelect SaveMode
        {
            get { return _saveMode; }
            set { _saveMode = value; }
        }

        public bool IsHighDefinitionCapture
        {
            get { return _isHighDefinitionCapture; }
            set { _isHighDefinitionCapture = value; }
        }
    }

    public class NGImage_SaveParamer
    {
        private ImageSaveFormat _imageFormat = ImageSaveFormat.BMP;
        private ImageSaveSelect _saveMode = ImageSaveSelect.不保存;
        // 旧配置只有 IsSave 布尔；该标记记录 SaveMode 是否被新配置显式赋值。
        private bool _saveModeExplicit = false;
        private bool _isSave = false;
        private ImageShowSelect _showMode = ImageShowSelect.不显示;
        // 旧配置只有 IsShow 布尔；该标记记录 ShowMode 是否被新配置显式赋值。
        private bool _showModeExplicit = false;
        private bool _isShow = false;

        public ImageSaveFormat ImageFormat
        {
            get { return _imageFormat; }
            set { _imageFormat = value; }
        }

        /// <summary>
        /// 保存模式（保存所有 / 保存OK / 保存NG / 不保存）。
        /// 旧 JSON 没有 SaveMode 时，按 IsSave 惰性迁移：勾选=保存NG，未勾选=不保存。
        /// </summary>
        public ImageSaveSelect SaveMode
        {
            get
            {
                if (!_saveModeExplicit)
                    return _isSave ? ImageSaveSelect.保存NG : ImageSaveSelect.不保存;
                return _saveMode;
            }
            set { _saveMode = value; _saveModeExplicit = true; }
        }

        /// <summary>旧配置兼容字段：仅用于读取旧 JSON 的勾选状态，新判定以 SaveMode 为准。</summary>
        public bool IsSave
        {
            get { return _isSave; }
            set { _isSave = value; }
        }

        /// <summary>
        /// 显示模式（所有小图 / OK小图 / NG小图 / 不显示）。
        /// 旧 JSON 没有 ShowMode 时，按 IsShow 惰性迁移：勾选=所有小图，未勾选=不显示。
        /// </summary>
        public ImageShowSelect ShowMode
        {
            get
            {
                if (!_showModeExplicit)
                    return _isShow ? ImageShowSelect.所有小图 : ImageShowSelect.不显示;
                return _showMode;
            }
            set { _showMode = value; _showModeExplicit = true; }
        }

        /// <summary>旧配置兼容字段：仅用于读取旧 JSON 的勾选状态，新判定以 ShowMode 为准。</summary>
        public bool IsShow
        {
            get { return _isShow; }
            set { _isShow = value; }
        }
    }

    public class Image3D_SaveParamer
    {
        private ImageDeepthSaveFormat _imageFormat = ImageDeepthSaveFormat.TIF;
        private bool _isCompressed = false;

        public ImageDeepthSaveFormat ImageFormat
        {
            get { return _imageFormat; }
            set { _imageFormat = value; }
        }

        public bool IsCompressed
        {
            get { return _isCompressed; }
            set { _isCompressed = value; }
        }
    }
}
