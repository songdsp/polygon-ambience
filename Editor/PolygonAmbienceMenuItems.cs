using UnityEditor;
using UnityEngine;

namespace PolygonAmbience.Editor
{
    /// <summary>
    /// GameObject → Audio → Polygon Ambience … entries (also in the Hierarchy context menu).
    /// </summary>
    public static class PolygonAmbienceMenuItems
    {
        const string k_MenuRoot = "GameObject/Audio/";
        const int k_Priority = 10;

        [MenuItem(k_MenuRoot + "Polygon Ambience Area", false, k_Priority)]
        static void CreateArea(MenuCommand command)
        {
            CreateZone("Polygon Ambience Area", command);
        }

        /// <summary>
        /// Creates a GameObject with a default <see cref="PolygonAmbienceArea"/> (8 × 8 m half hexagon + half star), placed at the
        /// Scene view pivot (or under the context object), registered with Undo and selected.
        /// Backend menu items (e.g. Wwise) call this and then add their own component.
        /// </summary>
        public static GameObject CreateZone(string name, MenuCommand command)
        {
            var go = new GameObject(name);
            var parent = command?.context as GameObject;

            if (parent != null)
            {
                GameObjectUtility.SetParentAndAlign(go, parent);
            }
            else
            {
                go.transform.position = GetPlacementPosition();
                // Put it into the active scene's root even if a prefab stage is open in the hierarchy.
                if (UnityEditor.SceneManagement.StageUtility.GetCurrentStageHandle() !=
                    UnityEditor.SceneManagement.StageUtility.GetMainStageHandle())
                {
                    UnityEditor.SceneManagement.StageUtility.PlaceGameObjectInCurrentStage(go);
                }
            }

            go.AddComponent<PolygonAmbienceArea>(); // Reset() supplies the defaults
            GameObjectUtility.EnsureUniqueNameForSibling(go);
            Undo.RegisterCreatedObjectUndo(go, "Create " + name);
            Selection.activeGameObject = go;
            return go;
        }

        /// <summary>Scene view pivot, dropped onto a collider below it when there is one.</summary>
        static Vector3 GetPlacementPosition()
        {
            SceneView view = SceneView.lastActiveSceneView;
            if (view == null)
                return Vector3.zero;

            Vector3 pivot = view.pivot;
            if (Physics.Raycast(pivot + Vector3.up * 50f, Vector3.down, out RaycastHit hit, 500f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                return hit.point;
            return pivot;
        }
    }
}
