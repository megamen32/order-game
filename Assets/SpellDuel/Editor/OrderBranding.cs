using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using System.Linq;

namespace SpellDuel
{
    public sealed class OrderBranding : IPreprocessBuildWithReport
    {
        public int callbackOrder => -10;
        public void OnPreprocessBuild(BuildReport report) => Apply();
        internal static void Apply()
        {
            var texture=AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/SpellDuel/Branding/OrderIcon.png");
            if(texture==null)throw new System.InvalidOperationException("Order app icon missing");
            foreach(var target in new[]{NamedBuildTarget.Standalone,NamedBuildTarget.iOS})
            {
                var sizes=PlayerSettings.GetIconSizes(target,IconKind.Application);
                if(sizes.Length>0)PlayerSettings.SetIcons(target,Enumerable.Repeat(texture,sizes.Length).ToArray(),IconKind.Application);
                if(sizes.Length>0&&PlayerSettings.GetIcons(target,IconKind.Application).Any(icon=>icon!=texture))
                    throw new System.InvalidOperationException("Order icon assignment failed for "+target);
            }
            AssetDatabase.SaveAssets();
            Debug.Log("ORDER_APP_ICON_ASSIGNED");
        }
    }
}
