using BetterSaveSlot.Core;
using Duckov.UI.MainMenu;
using JmcModLib.Reflection;
using JmcModLib.Utils;
using Saves;
using System;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using JmcModLib.UI;

namespace BetterSaveSlot.UI
{
    // =========================================================
    // 按钮逻辑控制器 
    // =========================================================
    public class SaveSlotActionButton : MonoBehaviour
    {
        internal static readonly string ModBtnName = "BetterSaveSlot_CopyBtn";
        private SaveSlotSelectionButton _parentSlotScript;
        private int _mySlotIndex;
        private Button _btn;
        private TextMeshProUGUI _text;

        private static readonly MethodAccessor RefreshMethodAccessor =
            MethodAccessor.Get(typeof(SaveSlotSelectionButton), "Refresh");
        private static readonly MethodAccessor GetBackupPathAccessor =
            MethodAccessor.Get(typeof(SavesSystem), "GetBackupPathByIndex", [typeof(int), typeof(int)]);
        private static readonly Func<int, int, string> GetBackupPathDelegate =
            (Func<int, int, string>)GetBackupPathAccessor.TypedDelegate!;

        private static int _backupListCount = -1;

        public void Init(SaveSlotSelectionButton parentScript, int slotIndex)
        {
            _parentSlotScript = parentScript;
            _mySlotIndex = slotIndex;
            _btn = GetComponent<Button>();
            _text = GetComponentInChildren<TextMeshProUGUI>();

            _btn.onClick.RemoveAllListeners();
            _btn.onClick.AddListener(OnBtnClick);

            CopyStateManager.OnStateChanged += UpdateDisplay;
            UpdateDisplay();

            if (_backupListCount == -1)
            {
                try
                {
                    var field = MemberAccessor.Get(typeof(SavesSystem), "BackupListCount");
                    _backupListCount = (int)field.GetValue(null);
                }
                catch
                {
                    // 与游戏 SavesSystem.BackupListCount(const 10) 对齐
                    _backupListCount = 10;
                }
            }
            L10n.LanguageChanged += OnLanguegeChanged;
        }

        private void OnDestroy()
        {
            L10n.LanguageChanged -= OnLanguegeChanged;
            CopyStateManager.OnStateChanged -= UpdateDisplay;
        }

        internal void OnLanguegeChanged(SystemLanguage language)
        {
            ModLogger.Debug($"检测到语言变更为 {language}， 正在重建槽位按钮...");
            UpdateDisplay();
        }

        private void OnBtnClick()
        {
            // 设定为源
            if (CopyStateManager.SourceSlotIndex == null)
            {
                string relPath = SavesSystem.GetFilePath(_mySlotIndex);
                string fullPath = GetAbsolutePath(relPath);

                if (!File.Exists(fullPath))
                {
                    ModLogger.Warn($"Slot {_mySlotIndex} 无文件，无法复制。");
                    return;
                }
                CopyStateManager.SetSource(_mySlotIndex);
            }
            // 取消
            else if (CopyStateManager.SourceSlotIndex == _mySlotIndex)
            {
                CopyStateManager.ClearSource();
            }
            // 粘贴 (包含覆盖检查)
            else
            {
                int sourceSlot = CopyStateManager.SourceSlotIndex.Value;
                int targetSlot = _mySlotIndex;

                // 检查目标槽位是否已有文件
                string targetRelPath = SavesSystem.GetFilePath(targetSlot);
                string targetFullPath = GetAbsolutePath(targetRelPath);

                if (File.Exists(targetFullPath))    // 有个存档位就会有个占位文件，不过不想处理了，刚好当一个快速删档的功能吧
                {
                    // --- 弹出警告 ---
                    ModLogger.Info($"目标 Slot {targetSlot} 已存在，请求用户确认...");

                    // 使用具名参数调用，代码可读性更强
                    SimpleConfirmUI.Show(
                        contextObject: transform, // 用于寻找 Canvas
                        message: $"<color=yellow>{L10n.Get("警告")}: {L10n.Get("覆盖存档")}</color>\n\n" +
                                 L10n.GetF("粘贴警告1", null, targetSlot) + "\n" +
                                 $"{L10n.Get("粘贴警告2")}\n" +
                                 L10n.Get("粘贴警告3"),
                        onConfirm: () =>
                        {
                            DoPaste(sourceSlot, targetSlot);
                        },
                        // 2. 关键点：传入 styleTemplate。
                        // 既然你是在一个 UI 按钮或者界面脚本里调用，直接传 'this' 即可。
                        // 弹窗会自动从 'this' 身上或子物体找字体，保持风格一致。
                        styleTemplate: this,

                        onCancel: () =>
                        {
                            ModLogger.Info("用户取消了覆盖操作。");
                        },

                        // 3. 传入本地化后的按钮文字 (库现在不负责翻译了)
                        confirmText: L10n.Get("覆盖存档"), // 或者 L10n.Get("确认")
                        cancelText: L10n.Get("取消操作"),  // 或者 L10n.Get("取消")

                        // 4. (可选) 确认为红色警告色
                        confirmColor: Color.red
                    );
                }
                else
                {
                    // 目标为空，直接粘贴
                    DoPaste(sourceSlot, targetSlot);
                }
            }
        }

        private void DoPaste(int sourceSlot, int targetSlot)
        {
            ModLogger.Info($"执行粘贴: {sourceSlot} -> {targetSlot}");

            try
            {
                string srcRelPath = SavesSystem.GetFilePath(sourceSlot);
                string targetRelPath = SavesSystem.GetFilePath(targetSlot);

                CopyFile(srcRelPath, targetRelPath, "主存档");

                for (int i = 0; i < _backupListCount; i++)
                {
                    string srcBackupRelPath = GetBackupPathDelegate(sourceSlot, i);
                    string targetBackupRelPath = GetBackupPathDelegate(targetSlot, i);
                    CopyFile(srcBackupRelPath, targetBackupRelPath, $"备份-{i}");
                }

                CopyStateManager.ClearSource();

                try
                {
                    RefreshMethodAccessor.InvokeVoid<SaveSlotSelectionButton>(_parentSlotScript);
                }
                catch (Exception e)
                {
                    ModLogger.Error($"刷新UI失败: {e}");
                }
            }
            catch (Exception ex)
            {
                ModLogger.Error($"粘贴过程出错: {ex}");
            }
        }

        private void CopyFile(string srcRelPath, string targetRelPath, string fileDesc)
        {
            if (string.IsNullOrEmpty(srcRelPath) || string.IsNullOrEmpty(targetRelPath)) return;

            string srcFull = GetAbsolutePath(srcRelPath);
            string targetFull = GetAbsolutePath(targetRelPath);

            if (File.Exists(srcFull))
            {
                try
                {
                    string targetDir = Path.GetDirectoryName(targetFull);
                    if (!Directory.Exists(targetDir)) Directory.CreateDirectory(targetDir);
                    File.Copy(srcFull, targetFull, true);

                    // File.Copy 绕过了 ES3 内存缓存；若目标为当前槽，UI(Refresh) 仍会读到旧数据，
                    // 必须重载该文件的 ES3 缓存。注意：ES3 缓存字典以 settings.path 原始字符串为 key，
                    // 游戏读写存档统一用 GetFilePath/GetBackupPathByIndex 的相对路径原串，
                    // 因此这里必须传 targetRelPath 而非绝对路径，否则 key 不匹配缓存不会生效
                    try { ES3.CacheFile(targetRelPath); }
                    catch (Exception ex) { ModLogger.Warn($"重载ES3缓存失败 {fileDesc}: {ex.Message}"); }
                }
                catch (Exception ex) { ModLogger.Error($"复制失败 {fileDesc}: {ex.Message}"); }
            }
            else
            {
                if (File.Exists(targetFull))
                {
                    try { File.Delete(targetFull); } catch { }
                }
            }
        }

        private string GetAbsolutePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            if (Path.IsPathRooted(path)) return path;
            return Path.Combine(Application.persistentDataPath, path);
        }

        private void UpdateDisplay()
        {
            if (_text == null) return;

            if (CopyStateManager.SourceSlotIndex == null)
            {
                _text.text = L10n.Get("复制");
                _text.color = Color.white;
            }
            else if (CopyStateManager.SourceSlotIndex == _mySlotIndex)
            {
                _text.text = L10n.Get("取消");
                _text.color = new Color(1f, 0.8f, 0.2f);
            }
            else
            {
                _text.text = L10n.Get("粘贴");
                _text.color = Color.green;
            }
        }

        // =========================================================
        // 确保按钮存在
        // =========================================================
        public static void EnsureButton(SaveSlotSelectionButton slotScript)
        {
            ModLogger.Debug($"尝试为对象 {slotScript.name} 检查/创建按钮...");
            // 1. 防止重复添加
            if (slotScript.transform.Find(ModBtnName) != null)
            {
                ModLogger.Debug($"对象 {slotScript.name} 已存在按钮，跳过。");
                return;
            }

            // 2. 获取 index
            var indexAccessor = MemberAccessor.Get(typeof(SaveSlotSelectionButton), "index");
            int slotIndex = indexAccessor.GetValue<SaveSlotSelectionButton, int>(slotScript);

            ModLogger.Debug($"正在创建按钮 -> 父物体: {slotScript.name}, 槽位Index: {slotIndex}");


            var simpleBtn = SimpleButton.Create<ContinueButton>(
                parent: slotScript.gameObject,
                text: "",      // 后面由UpdateDisplay更新
                onClick: null, // 这里不需要点击回调，因为 SaveSlotActionButton 会处理
                font: null,    // 传 null 让它沿用模板的字体
                width: 100f,
                height: 40f,
                anchor: new Vector2(1, 0.5f) // 右对齐，垂直居中
            );

            // SimpleButton 默认把 anchoredPosition 设为 (0,0)，需要左移 20
            simpleBtn.Rect.anchoredPosition = new Vector2(-20, 0);

            // 设置名字 (用于第1步的防止重复检查)
            simpleBtn.gameObject.name = ModBtnName;

            var actionScript = simpleBtn.gameObject.AddComponent<SaveSlotActionButton>();
            if (actionScript == null)
            {
                ModLogger.Error($"严重错误：SaveSlotActionButton 组件挂载失败！");
                return;
            }
            actionScript.Init(slotScript, slotIndex);
        }

        // =========================================================
        // 热重载恢复逻辑
        // =========================================================
        public static void ReapplyAll()
        {
            ModLogger.Info("正在为现有槽位补发按钮...");
            var allSlots = UnityEngine.Object.FindObjectsOfType<SaveSlotSelectionButton>(true);
            foreach (var slot in allSlots)
            {
                EnsureButton(slot);
            }
        }

        // =========================================================
        // 清理逻辑
        // =========================================================
        public static void Cleanup()
        {
            ModLogger.Info("清理复制按钮...");
            var allSlots = UnityEngine.Object.FindObjectsOfType<SaveSlotSelectionButton>(true);
            foreach (var slot in allSlots)
            {
                Transform modBtn = slot.transform.Find(ModBtnName);
                if (modBtn != null)
                {
                    UnityEngine.Object.DestroyImmediate(modBtn.gameObject);
                }
            }
        }
    }
}