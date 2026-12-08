using System;
using System.Collections.Generic;

namespace MyVerseXRSDK
{
    internal class EventModule
    {
        private static ObjectPoolModule objectPoolModule = new ObjectPoolModule();

        private Dictionary<string, IEventInfo> eventInfoDic = new Dictionary<string, IEventInfo>();

        #region 内部接口、内部类

        private interface IEventInfo { void Destory(); }

        /// <summary>无参事件信息</summary>
        private class EventInfo : IEventInfo
        {
            public Action action;
            public void Init(Action action) { this.action = action; }
            public void Destory()
            {
                action = null;
                objectPoolModule.PushObject(this);
            }
        }

        /// <summary>多参 Action 事件信息（通用泛型容器，无需按参数数量重载）</summary>
        private class MultipleParameterEventInfo<TAction> : IEventInfo where TAction : MulticastDelegate
        {
            public TAction action;
            public void Init(TAction action) { this.action = action; }
            public void Destory()
            {
                action = null;
                objectPoolModule.PushObject(this);
            }
        };
        #endregion

        #region 添加事件监听

        public void AddEventListener(string eventName, Action action)
        {
            if (string.IsNullOrEmpty(eventName) || action == null) return;
            if (eventInfoDic.TryGetValue(eventName, out IEventInfo existing))
            {
                if (existing is EventInfo info)
                {
                    info.action += action;
                }
                else
                {
                    MVXRSDKLog.Error($"EventModule.AddEventListener: 事件 '{eventName}' 参数签名冲突（已注册带参委托）");
                }
            }
            else
            {
                EventInfo eventInfo = objectPoolModule.GetObject<EventInfo>() ?? new EventInfo();
                eventInfo.Init(action);
                eventInfoDic.Add(eventName, eventInfo);
            }
        }

        /// <summary>多参监听（任意参数数量都走这条；MulticastDelegate 约束保证类型一致）</summary>
        public void AddEventListener<TAction>(string eventName, TAction action) where TAction : MulticastDelegate
        {
            if (string.IsNullOrEmpty(eventName) || action == null) return;
            if (eventInfoDic.TryGetValue(eventName, out IEventInfo eventInfo))
            {
                if (eventInfo is MultipleParameterEventInfo<TAction> info)
                {
                    info.action = (TAction)Delegate.Combine(info.action, action);
                }
                else
                {
                    MVXRSDKLog.Error($"EventModule.AddEventListener: 事件 '{eventName}' 参数签名冲突（期望 {typeof(TAction).Name}）");
                }
            }
            else AddMultipleParameterEventInfo(eventName, action);
        }

        private void AddMultipleParameterEventInfo<TAction>(string eventName, TAction action) where TAction : MulticastDelegate
        {
            MultipleParameterEventInfo<TAction> newEventInfo = objectPoolModule.GetObject<MultipleParameterEventInfo<TAction>>();
            if (newEventInfo == null) newEventInfo = new MultipleParameterEventInfo<TAction>();
            newEventInfo.Init(action);
            eventInfoDic.Add(eventName, newEventInfo);
        }
        #endregion

        #region 触发事件（按参数数量手写重载——避免 params 数组 GC / 装箱）

        public void EventTrigger(string eventName)
        {
            if (string.IsNullOrEmpty(eventName)) return;
            if (!eventInfoDic.TryGetValue(eventName, out IEventInfo eventInfo)) return;
            if (!(eventInfo is EventInfo info))
            {
                MVXRSDKLog.Error($"EventModule.EventTrigger: 事件 '{eventName}' 参数签名不匹配（期望无参）");
                return;
            }
            var handlers = info.action;
            if (handlers == null) return;
            foreach (var d in handlers.GetInvocationList())
            {
                try { ((Action)d).Invoke(); }
                catch (Exception ex) { MVXRSDKLog.Error($"EventModule.EventTrigger('{eventName}') 订阅者异常: {ex}"); }
            }
        }

        public void EventTrigger<T>(string eventName, T arg)
        {
            if (string.IsNullOrEmpty(eventName)) return;
            if (!eventInfoDic.TryGetValue(eventName, out IEventInfo eventInfo)) return;
            if (!(eventInfo is MultipleParameterEventInfo<Action<T>> info))
            {
                MVXRSDKLog.Error($"EventModule.EventTrigger: 事件 '{eventName}' 参数签名不匹配");
                return;
            }
            var handlers = info.action;
            if (handlers == null) return;
            foreach (var d in handlers.GetInvocationList())
            {
                try { ((Action<T>)d).Invoke(arg); }
                catch (Exception ex) { MVXRSDKLog.Error($"EventModule.EventTrigger('{eventName}') 订阅者异常: {ex}"); }
            }
        }

        public void EventTrigger<T0, T1>(string eventName, T0 arg0, T1 arg1)
        {
            if (string.IsNullOrEmpty(eventName)) return;
            if (!eventInfoDic.TryGetValue(eventName, out IEventInfo eventInfo)) return;
            if (!(eventInfo is MultipleParameterEventInfo<Action<T0, T1>> info))
            {
                MVXRSDKLog.Error($"EventModule.EventTrigger: 事件 '{eventName}' 参数签名不匹配");
                return;
            }
            var handlers = info.action;
            if (handlers == null) return;
            foreach (var d in handlers.GetInvocationList())
            {
                try { ((Action<T0, T1>)d).Invoke(arg0, arg1); }
                catch (Exception ex) { MVXRSDKLog.Error($"EventModule.EventTrigger('{eventName}') 订阅者异常: {ex}"); }
            }
        }

        public void EventTrigger<T0, T1, T2>(string eventName, T0 arg0, T1 arg1, T2 arg2)
        {
            if (string.IsNullOrEmpty(eventName)) return;
            if (!eventInfoDic.TryGetValue(eventName, out IEventInfo eventInfo)) return;
            if (!(eventInfo is MultipleParameterEventInfo<Action<T0, T1, T2>> info))
            {
                MVXRSDKLog.Error($"EventModule.EventTrigger: 事件 '{eventName}' 参数签名不匹配");
                return;
            }
            var handlers = info.action;
            if (handlers == null) return;
            foreach (var d in handlers.GetInvocationList())
            {
                try { ((Action<T0, T1, T2>)d).Invoke(arg0, arg1, arg2); }
                catch (Exception ex) { MVXRSDKLog.Error($"EventModule.EventTrigger('{eventName}') 订阅者异常: {ex}"); }
            }
        }

        #endregion

        #region 取消监听

        public void RemoveEventListener(string eventName, Action action)
        {
            if (string.IsNullOrEmpty(eventName) || action == null) return;
            if (eventInfoDic.TryGetValue(eventName, out IEventInfo eventInfo) && eventInfo is EventInfo info)
            {
                info.action -= action;
                if (info.action == null && eventInfoDic.Remove(eventName))
                {
                    info.Destory();
                }
            }
        }

        public void RemoveEventListener<TAction>(string eventName, TAction action) where TAction : MulticastDelegate
        {
            if (string.IsNullOrEmpty(eventName) || action == null) return;
            if (eventInfoDic.TryGetValue(eventName, out IEventInfo eventInfo) && eventInfo is MultipleParameterEventInfo<TAction> info)
            {
                info.action = (TAction)Delegate.Remove(info.action, action);
                if (info.action == null && eventInfoDic.Remove(eventName))
                {
                    info.Destory();
                }
            }
        }
        #endregion

        #region 移除事件

        public void RemoveEvent(string eventName)
        {
            if (eventInfoDic.Remove(eventName, out IEventInfo eventInfo))
            {
                eventInfo.Destory();
            }
        }

        public void Clear()
        {
            foreach (string eventName in eventInfoDic.Keys)
            {
                eventInfoDic[eventName].Destory();
            }
            eventInfoDic.Clear();
        }
        #endregion
    }
}
