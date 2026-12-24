using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Masterkey.Build
{
    /// <summary>
    /// 依 tools/anim/export_actions.py 輸出的 build/anim/clips.json 建立 Masterkey 自製 clip
    /// （Assets/Masterkey/Animations/&lt;clip&gt;.anim）。AnimControllerBuilder 優先使用這些 clip。
    /// 曲線是逐幀取樣、Unity 本地座標，關鍵影格之間線性內插。沒有 clips.json 時不建立（狀態沿用暫代 clip）。
    /// </summary>
    public static class AnimImporter
    {
        public const string ClipsPath = "../../build/anim/clips.json";

        public static int Import()
        {
            if (!File.Exists(ClipsPath)) return 0;
            var data = JsonUtility.FromJson<ClipFile>(File.ReadAllText(ClipsPath));
            PrefabBuilder.Folder(AnimControllerBuilder.AuthoredClipFolder);
            foreach (var c in data.clips)
            {
                var path = $"{AnimControllerBuilder.AuthoredClipFolder}/{c.name}.anim";
                AssetDatabase.DeleteAsset(path);
                var clip = new AnimationClip { name = c.name, frameRate = data.fps };
                foreach (var t in c.curves)
                {
                    Set(clip, t, "m_LocalPosition.x", t.px);
                    Set(clip, t, "m_LocalPosition.y", t.py);
                    Set(clip, t, "m_LocalPosition.z", t.pz);
                    Set(clip, t, "m_LocalRotation.x", t.qx);
                    Set(clip, t, "m_LocalRotation.y", t.qy);
                    Set(clip, t, "m_LocalRotation.z", t.qz);
                    Set(clip, t, "m_LocalRotation.w", t.qw);
                }
                clip.EnsureQuaternionContinuity();
                if (c.loop)
                {
                    var settings = AnimationUtility.GetAnimationClipSettings(clip);
                    settings.loopTime = true;
                    AnimationUtility.SetAnimationClipSettings(clip, settings);
                }
                if (Math.Abs(clip.length - c.lengthSec) > 0.5f / data.fps)
                    throw new InvalidOperationException($"{c.name}: clip length {clip.length} != {c.lengthSec}");
                AssetDatabase.CreateAsset(clip, path);
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[MK-UNITY] authored clips: {data.clips.Length}");
            return data.clips.Length;
        }

        private static void Set(AnimationClip clip, Track t, string property, float[] values)
        {
            if (values == null || values.Length != t.times.Length)
                throw new InvalidOperationException($"{clip.name} {t.path} {property}: {values?.Length ?? 0} values for {t.times.Length} times");
            var curve = new AnimationCurve();
            for (var i = 0; i < values.Length; i++) curve.AddKey(new Keyframe(t.times[i], values[i]));
            for (var i = 0; i < curve.length; i++)
            {
                AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.Linear);
                AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.Linear);
            }
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(t.path, typeof(Transform), property), curve);
        }

#pragma warning disable 0649
        [Serializable] private class ClipFile { public int fps; public Clip[] clips; }
        [Serializable] private class Clip { public string name; public float lengthSec; public bool loop; public Track[] curves; }
        [Serializable] private class Track { public string path; public float[] times; public float[] px; public float[] py; public float[] pz; public float[] qx; public float[] qy; public float[] qz; public float[] qw; }
#pragma warning restore 0649
    }
}
