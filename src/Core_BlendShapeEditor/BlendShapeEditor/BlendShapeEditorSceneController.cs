using System.Collections;
using System.Collections.Generic;
using BlendShapeEditor.Topology;
using ExtensibleSaveFormat;
using KKAPI.Studio;
using KKAPI.Studio.SaveLoad;
using KKAPI.Utilities;
using Studio;
using UnityEngine;

namespace BlendShapeEditor
{
	public class BlendShapeEditorSceneController : SceneCustomFunctionController
	{
		private const string SubdivisionDataKey = "subdivisions";
		private const int SubdivisionDataVersion = 1;

		protected override void OnSceneSave()
		{
			var subdivided = new Dictionary<int, SubdivisionData>();
			foreach (KeyValuePair<int, ObjectCtrlInfo> entry in Studio.Studio.Instance.dicObjectCtrl)
			{
				var item = entry.Value as OCIItem;
				var ctrl = item?.objectItem ? item.objectItem.GetComponent<BlendShapeEditorItemController>() : null;
				if (ctrl && !ctrl.Subdivisions.IsEmpty)
					subdivided[entry.Key] = ctrl.Subdivisions;
			}

			if (subdivided.Count == 0)
			{
				SetExtendedData(null);
				return;
			}
			var saved = new PluginData { version = SubdivisionDataVersion };
			saved.data[SubdivisionDataKey] = TopologySerializer.WriteScene(subdivided);
			SetExtendedData(saved);
		}

		protected override void OnSceneLoad(SceneOperationKind operation, ReadOnlyDictionary<int, ObjectCtrlInfo> loadedItems)
		{
			if (operation == SceneOperationKind.Clear || operation == SceneOperationKind.Load)
			{
				foreach (BlendShapeEditorItemController ctrl in FindObjectsOfType<BlendShapeEditorItemController>())
					Destroy(ctrl);
				MeshHelper.PurgeDestroyed();
			}

			if (operation == SceneOperationKind.Load || operation == SceneOperationKind.Import)
				StartCoroutine(RestoreSubdivisionsNextFrame(loadedItems));
		}

		/// Item controllers destroyed above only disappear at the end of the frame, so the saved subdivisions are
		/// attached to fresh ones one frame later.
		private IEnumerator RestoreSubdivisionsNextFrame(ReadOnlyDictionary<int, ObjectCtrlInfo> loadedItems)
		{
			yield return null;

			PluginData saved = GetExtendedData();
			if (saved == null || !saved.data.TryGetValue(SubdivisionDataKey, out object bytes))
				yield break;
			Dictionary<int, SubdivisionData> bySceneId = TopologySerializer.ReadScene(bytes as byte[]);
			if (bySceneId == null)
				yield break;

			foreach (KeyValuePair<int, SubdivisionData> entry in bySceneId)
			{
				if (!loadedItems.TryGetValue(entry.Key, out ObjectCtrlInfo info) || !(info is OCIItem item) || !item.objectItem)
					continue;
				var ctrl = item.objectItem.GetOrAddComponent<BlendShapeEditorItemController>();
				ctrl.ItemCtrlInfo = item;
				ctrl.Subdivisions = entry.Value;
				ctrl.ReplaySubdivisionsNextFrame();
			}
		}

		protected override void OnObjectDeleted(ObjectCtrlInfo objectCtrlInfo)
		{
			if (!StudioUI.Window.IsEditMode) return;
			string objectPath;
			switch (objectCtrlInfo)
			{
				case OCIChar cha:
					objectPath = cha.charInfo.gameObject.GetFullPath();
					break;
				case OCIItem item:
					objectPath = item.objectItem.GetFullPath();
					break;
				default:
					return; // BSE only works on Characters and Items
			}
			if (StudioUI.Overlay.GetCurrentRenderer().GetFullPath().StartsWith(objectPath)) // simple parent check
				StudioUI.Overlay.DoExitEditMode();
			base.OnObjectDeleted(objectCtrlInfo);
		}
	}
}
