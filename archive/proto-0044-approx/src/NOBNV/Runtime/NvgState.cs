using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;

namespace NOBNV
{
    internal static class NvgState
    {
        private static readonly Type NvType = typeof(NightVision);
        private static readonly FieldInfo SelectedField = NvType.GetField("nightVisSelected", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo ActiveField = NvType.GetField("nightVisActive", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo VolumeField = NvType.GetField("postProcessing", BindingFlags.Instance | BindingFlags.NonPublic);

        internal static bool IsActive
        {
            get
            {
                try
                {
                    NightVision nv = NightVision.i;
                    return nv != null && ActiveField != null && (bool)ActiveField.GetValue(nv);
                }
                catch { return false; }
            }
        }

        internal static void ForceOn()
        {
            try
            {
                NightVision nv = NightVision.i;
                if (nv == null) return;
                SelectedField?.SetValue(nv, true);
                ActiveField?.SetValue(nv, true);
                if (VolumeField != null && VolumeField.GetValue(nv) is Volume volume)
                    volume.enabled = true;
                LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
                if (level != null && level.PostProcessing != null)
                    level.PostProcessing.enabled = false;
            }
            catch (Exception e) { LogEx.Warn("ForceOn failed: " + e.Message); }
        }
    }
}