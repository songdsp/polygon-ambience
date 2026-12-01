using UnityEditor;

namespace PolygonAmbience.Wwise.Editor
{
    static class PolygonAmbienceWwiseMenuItems
    {
        [MenuItem("GameObject/Audio/Polygon Ambience Area (Wwise)", false, 11)]
        static void CreateWwiseArea(MenuCommand command)
        {
            var go = PolygonAmbience.Editor.PolygonAmbienceMenuItems.CreateZone("Polygon Ambience Area (Wwise)", command);
            go.AddComponent<PolygonAmbienceWwiseEmitter>();
        }
    }
}
