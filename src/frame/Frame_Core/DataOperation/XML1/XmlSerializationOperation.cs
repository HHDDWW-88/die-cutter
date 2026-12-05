using Extensions;
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Formatters.Binary;
using System.Text;
using System.Xml.Serialization;
namespace Frame_Core
{
    /// <summary>
    /// XML文件操作类
    /// </summary>
    [Serializable]
    public class XmlSerializationOperation : FileSettingsLog
    {
       // public XmlSerializationOperation() { }

        /// <summary>
        /// XML文件路径
        /// </summary>
        public string filePath = string.Empty;
        private string fileFullPath = string.Empty;
        /// <summary>
        /// 保存XML文件
        /// </summary>
        /// <returns>true=保存成功，false=保存失败</returns>
        public bool Save()
        {
            try
            {
                fileFullPath = string.Format(filePath + ".xml");
                var result = XmlSerialization.ObjectToXml(fileFullPath, this);
                return result;
            }
            catch (Exception ex)
            {
                return false;
            }
        }

        /// <summary>
        /// 读取XML文件
        /// </summary>
        public object Read()
        {
            object result = null;
            fileFullPath = string.Format(filePath + ".xml");
            try
            {
                if (File.Exists(fileFullPath))
                {
                    result = XmlSerialization.XmlToObject(fileFullPath, this.GetType());
                    // 运行时路径以本次读取位置为准，忽略文件里记录的旧机器路径
                    XmlSerializationOperation operation = result as XmlSerializationOperation;
                    if (operation != null)
                    {
                        operation.filePath = filePath;
                        operation.fileFullPath = fileFullPath;
                        operation.FilePath = FilePath;
                    }
                }
                else
                {
                    if (Save())
                    {
                        return Read();
                    }
                }
            }
            catch (Exception ex)
            {
                return null;
            }
            return result;
        }
    }
}
