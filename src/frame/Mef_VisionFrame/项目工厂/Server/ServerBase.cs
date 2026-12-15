using Frame_Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Mef_VisionFrame
{
    public abstract class ServerBase : AThreadManageBase
    {
        public ModelBase BaseData { get; }
        public ServerBase(ModelBase modelBase) { BaseData = modelBase; }

        public abstract event Action RefreshToolView;
        public abstract event Action RefreshView;
        public abstract event Action InitView;
        public abstract List<StatusLabelItem>  GetStatusBarInfo();

        public abstract bool StartFilmRoll(string filmRollName);

        public abstract bool StopFilmRoll();

        public abstract void Reset();

        public abstract bool StartRun();

        public abstract bool StopRun();

        public abstract void DataSave();

        public abstract void DataProcess();

        public abstract void Communication();

        public abstract void ClearCutData(bool isSendPLC);

        public abstract void Udpate();

        /// <summary>配方发布后同步服务端从配方派生的运行参数；默认无操作，由机型覆盖。</summary>
        public virtual void ApplyRecipeChange() { }


        /// <summary>
        /// 报警复位
        /// </summary>
        public abstract void AlarmReset();

        /// <summary>
        /// 发送停机报警
        /// </summary>
        public abstract void SendStopAlarm(int index);

        /// <summary>
        /// 发送停机报警
        /// </summary>
        public abstract void SendStopAlarm(string msg);

        /// <summary>
        /// 发送报警
        /// </summary>
        public abstract void SendAlarm(int index);

        /// <summary>
        /// 发送报警
        /// </summary>
        public abstract void SendAlarm(string msg);
    }
}
