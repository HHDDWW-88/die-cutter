using NPOI.SS.Formula.Functions;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Frame_Core
{
    public static class CraftExtension
    {
        public static string GetProcessFileBasePath(string CraftBasePath, MaterialCrafEnum craftType, string recipeName)
        {
            string typeDir = Path.Combine(CraftBasePath, craftType.ToString(), recipeName);

            return typeDir;
        }

        public static string GetProcessFilePath(string CraftBasePath, MaterialCrafEnum craftType, string recipeName)
        {
            string typeDir = Path.Combine(CraftBasePath, craftType.ToString(), recipeName, "Process");
            //// 自动创建工艺分类文件夹
            //if (!Directory.Exists(typeDir))
            //{
            //    Directory.CreateDirectory(typeDir);
            //}
            return typeDir;
        }

        public static string GetProcessInstanceFilePath(string CraftBasePath, MaterialCrafEnum craftType, string recipeName)
        {
            return Path.Combine(GetProcessFilePath(CraftBasePath, craftType, recipeName), $"Instance.xml");
        }
        public static string GetRecipeFilePath(string CraftBasePath, MaterialCrafEnum craftType, string recipeName, bool isGetSuffix = true)
        {
            string typeDir = Path.Combine(CraftBasePath, craftType.ToString());
            // 自动创建工艺分类文件夹
            if (!Directory.Exists(typeDir))
            {
                Directory.CreateDirectory(typeDir);
            }
            if (isGetSuffix)
            {
                return Path.Combine(typeDir, $"{recipeName}.json");
            }
            else
            {
                return Path.Combine(typeDir, $"{recipeName}");
            }
        }
        /// <summary>
        /// 保存前备份配方 JSON。tag 区分清理备份与自动保存备份。
        /// 备份统一放在配方同级的 _backup/配方名 目录，避免混在配方目录里被一起复制；
        /// 自动备份内容与最新备份一致时跳过，并保留最近 10 份 + 最近 30 天每天最新的一份。
        /// 返回备份文件路径；源文件不存在时返回 null。
        /// </summary>
        public static string BackupRecipeFile(string recipeJsonPath, string tag = "bak")
        {
            if (string.IsNullOrWhiteSpace(recipeJsonPath) || !File.Exists(recipeJsonPath)) return null;

            string suffix = string.IsNullOrWhiteSpace(tag) ? "bak" : tag.Trim();
            string directory = Path.Combine(Path.GetDirectoryName(recipeJsonPath),
                "_backup", Path.GetFileNameWithoutExtension(recipeJsonPath));
            string fileName = Path.GetFileName(recipeJsonPath);
            Directory.CreateDirectory(directory);

            bool isAuto = string.Equals(suffix, "bak-auto", StringComparison.OrdinalIgnoreCase);
            if (isAuto)
            {
                string latest = GetLatestAutoBackup(directory, fileName);
                if (latest != null && FilesEqual(recipeJsonPath, latest))
                    return latest; // 内容没变，不重复备份
            }

            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            string backup = Path.Combine(directory, $"{fileName}.{suffix}-{stamp}");

            int index = 1;
            while (File.Exists(backup))
                backup = Path.Combine(directory, $"{fileName}.{suffix}-{stamp}-{index++}");

            File.Copy(recipeJsonPath, backup, false);

            if (isAuto)
                TrimAutoBackups(directory, fileName);

            return backup;
        }

        private static string GetLatestAutoBackup(string directory, string fileName)
        {
            string[] files = Directory.GetFiles(directory, fileName + ".bak-auto-*");
            if (files.Length == 0) return null;
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            return files[files.Length - 1];
        }

        private static bool FilesEqual(string left, string right)
        {
            try
            {
                return File.ReadAllBytes(left).SequenceEqual(File.ReadAllBytes(right));
            }
            catch
            {
                return false;
            }
        }

        private static void TrimAutoBackups(string directory, string fileName)
        {
            const int keepCount = 10;
            const int keepDays = 30;
            try
            {
                string[] files = Directory.GetFiles(directory, fileName + ".bak-auto-*");
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);

                // 最近 10 份
                HashSet<string> keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = files.Length - 1; i >= 0 && keep.Count < keepCount; i--)
                    keep.Add(files[i]);

                // 最近 30 天每天最新的一份
                DateTime cutoff = DateTime.Now.Date.AddDays(-keepDays);
                HashSet<DateTime> days = new HashSet<DateTime>();
                for (int i = files.Length - 1; i >= 0; i--)
                {
                    DateTime time = ParseAutoBackupTime(files[i]);
                    if (time == DateTime.MinValue || time.Date < cutoff) continue;
                    if (days.Add(time.Date)) keep.Add(files[i]);
                }

                foreach (string file in files)
                {
                    if (keep.Contains(file)) continue;
                    try { File.Delete(file); } catch { }
                }
            }
            catch
            {
                // 清理旧备份失败不影响本次保存
            }
        }

        private static DateTime ParseAutoBackupTime(string path)
        {
            string name = Path.GetFileName(path);
            int index = name.LastIndexOf(".bak-auto-", StringComparison.OrdinalIgnoreCase);
            if (index < 0) return DateTime.MinValue;
            string stamp = name.Substring(index + ".bak-auto-".Length);
            if (stamp.Length > 15) stamp = stamp.Substring(0, 15); // 同秒重复时带 -1/-2 后缀
            DateTime result;
            return DateTime.TryParseExact(stamp, "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out result)
                ? result
                : DateTime.MinValue;
        }

        public static void SaveCraft(this CraftBase craftBase, string CraftBasePath, MaterialCrafEnum craftType, string recipeName)
        {
            if (craftBase == null) return;
            craftBase.filePath = CraftExtension.GetRecipeFilePath(CraftBasePath, craftType, recipeName, false);
            craftBase.Save();

        }

        public static T ReadCraft<T>(this CraftBase craftBase, string CraftBasePath, MaterialCrafEnum craftType, string recipeName, int length) where T : CraftBase, new()
        {
            if (craftBase == null) craftBase = new CraftBase();
            string recipeFilePath = CraftExtension.GetRecipeFilePath(CraftBasePath, craftType, recipeName, false);
            T craftBase1;
            craftBase.filePath = recipeFilePath;
            craftBase1 = craftBase.Read<T>();
            bool isNew = craftBase1 == null;
            if (isNew)
            {
                craftBase1 = new T();
            }
            craftBase1.CraftType = craftType;
            craftBase1.RecipeName = recipeName;
            craftBase1.filePath = recipeFilePath;
            craftBase1.fileFullPath = recipeFilePath + ".json"; // 路径以本次实际读取位置为准，不沿用配方里残留的旧机器绝对路径
            craftBase1.Init(length);

            // 布尔全局变量统一为 1/0（兼容旧配方的 true/false），保存时落盘
            if (craftBase1 is CraftParam_DieCutBase dieCutCraft)
            {
                dieCutCraft.NormalizeBoolGlobalVariables();
            }

            // 首次读取（配方文件不存在或损坏）：Init 装配出的完整结构必须落盘，
            // 否则磁盘上只会留下 Read 时那个未 Init 的空壳，配方永远"看起来是空的"。
            if (isNew)
            {
                craftBase1.Save();
            }

            return craftBase1;
        }


        public static void SortID(this List<DefectCraft_DieCuttingCut> loadList)
        {
            if (loadList == null) return;

            for (int i = 0; i < loadList.Count; i++) 
            {
                loadList[i].Id = i + 1;
            }
        }

        public static void SortID(this List<SizeCraft_DieCuttingCut> loadList)
        {
            if (loadList == null) return;

            for (int i = 0; i < loadList.Count; i++)
            {
                loadList[i].Id = i + 1;
            }
        }

        public static void SortID(this List<SizeCraftStation_DieCuttingCut> loadList)
        {
            if (loadList == null) return;

            for (int i = 0; i < loadList.Count; i++)
            {
                loadList[i].Id = i + 1;
            }
        }

        /// <summary>
        /// 按指定顺序添加变量到目标集合，优先使用本地读取的缓存数据
        /// </summary>
        /// <param name="targetList">最终存放的全局集合 M_GlobalVariable.l_GlobalVariableItems</param>
        /// <param name="loadList">本地读取上来的原始数据集合</param>
        /// <param name="name">变量唯一名称</param>
        public static void AddVariableByOrder(this List<SizeCraft_DieCuttingCut> targetList, List<SizeCraft_DieCuttingCut> loadList, string name, CalcFormulaEnum calcFormulaEnum, string dataSourceName1, string dataSourceName2, bool isDefault = false)
        {
            if (targetList == null)
                targetList = new List<SizeCraft_DieCuttingCut>();
            if (loadList == null)
                loadList = new List<SizeCraft_DieCuttingCut>();

            // 查找本地读取的同名变量
            SizeCraft_DieCuttingCut loadItem = loadList.FirstOrDefault(p => p.Name == name);
            SizeCraft_DieCuttingCut newItem;

            if (loadItem != null)
            {
                // 本地存在：复用读取到的值
                newItem = loadItem;
                if (isDefault)
                {
                    newItem.Describe = name;
                    newItem.CalcFormula = (int)calcFormulaEnum;             
                    newItem.DataSource1 = dataSourceName1;
                    newItem.DataSource2 = dataSourceName2;
                }
            }
            else
            {
                // 本地不存在：使用传入默认参数
                newItem = new SizeCraft_DieCuttingCut()
                {
                    Name = name,
                    Describe = name,
                    CalcFormula = (int)calcFormulaEnum,
                    DataSource1 = dataSourceName1,
                    DataSource2 = dataSourceName2
                };
            }

            // 按调用顺序追加到目标集合，顺序完全由你调用先后决定
            targetList.Add(newItem);
        }

        /// <summary>
        /// 按指定顺序添加变量到目标集合，优先使用本地读取的缓存数据
        /// </summary>
        /// <param name="targetList">最终存放的全局集合 M_GlobalVariable.l_GlobalVariableItems</param>
        /// <param name="loadList">本地读取上来的原始数据集合</param>
        /// <param name="name">变量唯一名称</param>
        public static void AddVariableByOrder(this List<DefectCraft_DieCuttingCut> targetList, List<DefectCraft_DieCuttingCut> loadList, string name)
        {
            if (targetList == null)
                targetList = new List<DefectCraft_DieCuttingCut>();
            if (loadList == null)
                loadList = new List<DefectCraft_DieCuttingCut>();

            // 查找本地读取的同名变量
            DefectCraft_DieCuttingCut loadItem = loadList.FirstOrDefault(p => p.Name == name);
            DefectCraft_DieCuttingCut newItem;

            if (loadItem != null)
            {
                // 本地存在：复用读取到的值
                newItem = loadItem;
            }
            else
            {
                // 本地不存在：使用传入默认参数
                newItem = new DefectCraft_DieCuttingCut()
                {
                    Name = name,
                    Describe = name,
                };
            }

            // 按调用顺序追加到目标集合，顺序完全由你调用先后决定
            targetList.Add(newItem);
        }

        /// <summary>
        /// 按指定顺序添加变量到目标集合，优先使用本地读取的缓存数据
        /// </summary>
        /// <param name="targetList">最终存放的全局集合 M_GlobalVariable.l_GlobalVariableItems</param>
        /// <param name="loadList">本地读取上来的原始数据集合</param>
        /// <param name="name">变量唯一名称</param>
        public static void AddVariableByOrder(this List<SizeCraftStation_DieCuttingCut> targetList, List<SizeCraftStation_DieCuttingCut> loadList, string name, CalcFormulaEnum calcFormulaEnum, int camIndex1, string dataSourceName1, int camIndex2, string dataSourceName2, bool isDefault = false)
        {
            if (targetList == null)
                targetList = new List<SizeCraftStation_DieCuttingCut>();
            if (loadList == null)
                loadList = new List<SizeCraftStation_DieCuttingCut>();

            // 查找本地读取的同名变量
            SizeCraftStation_DieCuttingCut loadItem = loadList.FirstOrDefault(p => p.Name == name);
            SizeCraftStation_DieCuttingCut newItem;

            if (loadItem != null)
            {
                // 本地存在：复用读取到的值
                newItem = loadItem;
                if (isDefault)
                {
                    newItem.Describe = name;
                    newItem.CalcFormula = (int)calcFormulaEnum;
                    newItem.CameraId1 = camIndex1;
                    newItem.CameraId2 = camIndex2;
                    newItem.DataSource1 = dataSourceName1;
                    newItem.DataSource2 = dataSourceName2;
                }
            }
            else
            {
                // 本地不存在：使用传入默认参数
                newItem = new SizeCraftStation_DieCuttingCut()
                {
                    Name = name,
                    Describe = name,
                    CalcFormula = (int)calcFormulaEnum,
                    CameraId1 = camIndex1,
                    CameraId2 = camIndex2,
                    DataSource1 = dataSourceName1,
                    DataSource2 = dataSourceName2,
                };
            }

            // 按调用顺序追加到目标集合，顺序完全由你调用先后决定
            targetList.Add(newItem);
        }

        /// <summary>
        /// 按指定顺序追加变量到目标集合，优先使用本地读取的缓存数据
        /// </summary>
        /// <param name="targetList">最终存放的全局集合 M_GlobalVariable.l_GlobalVariableItems</param>
        /// <param name="loadList">本地读取上来的原始数据集合</param>
        /// <param name="name">变量唯一名称</param>
        public static void AppVariableByOrder(this  List<DefectCraft_DieCuttingCut> loadList, string name)
        {          
            if (loadList == null)
                loadList = new List<DefectCraft_DieCuttingCut>();

            // 查找本地读取的同名变量
            DefectCraft_DieCuttingCut loadItem = loadList.FirstOrDefault(p => p.Name == name);
            DefectCraft_DieCuttingCut newItem;

            if (loadItem != null)
            {
                // 本地存在：复用读取到的值
                newItem = loadItem;
            }
            else
            {
                // 本地不存在：使用传入默认参数
                newItem = new DefectCraft_DieCuttingCut()
                {
                    Name = name,
                    Describe = name,
                };
                // 按调用顺序追加到目标集合，顺序完全由你调用先后决定
                loadList.Add(newItem);
            }
   
        }

         
        public static void AppVariableByOrder(this List<SizeCraftStation_DieCuttingCut> loadList, string name, CalcFormulaEnum calcFormulaEnum, int camIndex1, string dataSourceName1, int camIndex2, string dataSourceName2, bool isDefault = false)
        {
            if (loadList == null)
                loadList = new List<SizeCraftStation_DieCuttingCut>();

            // 查找本地读取的同名变量
            SizeCraftStation_DieCuttingCut loadItem = loadList.FirstOrDefault(p => p.Name == name);
            SizeCraftStation_DieCuttingCut newItem;


            if (loadItem != null)
            {
                //           
                if (isDefault)
                {
                    loadItem.Describe = name;
                    loadItem.CalcFormula = (int)calcFormulaEnum;
                    loadItem.CameraId1 = camIndex1;
                    loadItem.CameraId2 = camIndex2;
                    loadItem.DataSource1 = dataSourceName1;
                    loadItem.DataSource2 = dataSourceName2;
                }
            }
            else
            {
                // 本地不存在：使用传入默认参数
                newItem = new SizeCraftStation_DieCuttingCut()
                {
                    Name = name,
                    Describe = name,
                    CalcFormula = (int)calcFormulaEnum,
                    CameraId1 = camIndex1,
                    CameraId2 = camIndex2,
                    DataSource1 = dataSourceName1,
                    DataSource2 = dataSourceName2,
                };
                // 按调用顺序追加到目标集合，顺序完全由你调用先后决定
                loadList.Add(newItem);
            }

        }
    }
}
