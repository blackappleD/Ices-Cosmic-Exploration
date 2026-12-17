using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ICE.ConfigFiles
{
    public static class EzConfigExtensions
    {
        private static readonly object _saveLock = new object();
        // 按配置对象分别防抖：切换角色时，上一个角色待写的保存不会被新角色的保存取消
        private static readonly Dictionary<Config, CancellationTokenSource> _pending = new(ReferenceEqualityComparer.Instance);

        public static void SaveDebounced(Config config, int delayMs = 500)
        {
            lock (_saveLock)
            {
                if (_pending.TryGetValue(config, out var old))
                    old.Cancel();
                var cts = new CancellationTokenSource();
                _pending[config] = cts;

                _ = Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(delayMs, cts.Token);
                        lock (_saveLock)
                        {
                            if (_pending.TryGetValue(config, out var cur) && cur == cts)
                                _pending.Remove(config);
                        }
                        config.Save();
                    }
                    catch (OperationCanceledException)
                    {
                        // Newer save cancelled this one
                    }
                    catch (Exception ex)
                    {
                        PluginLog.Error($"Failed to save config: {ex}");
                    }
                });
            }
        }

        /// <summary>立即写入该配置所有待写的防抖保存（切换角色 / 卸载插件前调用）。</summary>
        public static void Flush(Config config)
        {
            bool had;
            lock (_saveLock)
            {
                had = _pending.Remove(config, out var cts);
                cts?.Cancel();
            }
            if (had)
                config.Save();
        }
    }
}
