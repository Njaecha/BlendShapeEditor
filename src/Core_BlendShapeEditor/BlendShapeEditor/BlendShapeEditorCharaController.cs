using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BlendShapeEditor.Topology;
using ExtensibleSaveFormat;
using KKAPI;
using KKAPI.Chara;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BlendShapeEditor
{
	public class BlendShapeEditorCharaController : CharaCustomFunctionController, ITopologyOwner
	{
		private const string SubdivisionDataKey = "subdivisions";
		private const int SubdivisionDataVersion = 1;

		public SubdivisionData Subdivisions { get; private set; } = new SubdivisionData();

		private readonly Dictionary<string, DeformData> _sessionData = new Dictionary<string, DeformData>();

		public Transform RootTransform
		{
			get
			{
				ChaControl ctrl = ChaControl;
				return ctrl ? ctrl.transform : null;
			}
		}

		public DeformData GetOrCreateDeformData(Renderer renderer)
		{
			if (!renderer || !RootTransform)
				return null;
			string path = RootTransform.GetPathToChild(renderer.transform);
			if (_sessionData.TryGetValue(path, out DeformData data)) return data;
			data = new DeformData(path);
			_sessionData[path] = data;
			return data;
		}

		/// Layer stack shared by a set of renderers edited together. Sorts `renderers` in place by path:
		/// the shared deltas are laid out part after part in that order, so callers must use it as-is.
		public DeformData GetOrCreateDeformData(List<Renderer> renderers)
		{
			if (renderers == null || renderers.Count == 0 || renderers.Any(r => !r) || !RootTransform)
				return null;
			if (renderers.Count == 1)
				return GetOrCreateDeformData(renderers[0]);
			string key = DeformDataKeys.SortAndBuildKey(RootTransform, renderers);
			if (_sessionData.TryGetValue(key, out DeformData data)) return data;
			data = new DeformData(key);
			_sessionData[key] = data;
			return data;
		}

		public DeformData GetDeformData(Renderer renderer)
		{
			if (!renderer || !RootTransform)
				return null;
			string path = RootTransform.GetPathToChild(renderer.transform);
			_sessionData.TryGetValue(path, out DeformData data);
			return data;
		}

		public List<Renderer> GetAllRenderers() => CollectCharacterRenderers(ChaControl, RootTransform);

		public bool CanSubdivide(Renderer renderer, out string reason)
		{
			reason = null;
			if (!BlendShapeEditorPlugin.TopologyHooksInstalled)
			{
				reason = "Subdivision is disabled because BlendshapeCreator could not be hooked.";
				return false;
			}
			ChaControl chara = ChaControl;
			if (chara && (IsUnder(renderer, chara.objBody) || IsUnder(renderer, chara.objHead)))
				return true;
			reason = "Only the body and head of a character can be subdivided.";
			return false;
		}

		public int RemapLayers(string rendererPath, SubdivisionResult result)
		{
			return LayerRemapper.Remap(_sessionData, rendererPath, result);
		}

		protected override void OnReload(GameMode currentGameMode, bool maintainState)
		{
			if (!maintainState)
				_sessionData.Clear();

			Subdivisions = LoadSubdivisions();
			if (!Subdivisions.IsEmpty)
				StartCoroutine(ReplaySubdivisionsNextFrame());
		}

		protected override void OnCardBeingSaved(GameMode currentGameMode)
		{
			if (Subdivisions.IsEmpty)
			{
				SetExtendedData(null);
				return;
			}
			var saved = new PluginData { version = SubdivisionDataVersion };
			saved.data[SubdivisionDataKey] = TopologySerializer.Write(Subdivisions);
			SetExtendedData(saved);
		}

		private SubdivisionData LoadSubdivisions()
		{
			PluginData saved = GetExtendedData();
			if (saved != null && saved.data.TryGetValue(SubdivisionDataKey, out object bytes))
				return TopologySerializer.Read(bytes as byte[]) ?? new SubdivisionData();
			return new SubdivisionData();
		}

		/// BlendshapeCreator replays through its own hook as well; this covers characters with no saved shapes.
		private IEnumerator ReplaySubdivisionsNextFrame()
		{
			yield return null;
			TopologyReplay.Run(RootTransform, Subdivisions);
		}

		private static bool IsUnder(Renderer renderer, GameObject part)
		{
			return part && renderer.transform.IsChildOf(part.transform);
		}

		public static string GetRelativePath(Transform root, Transform target)
		{
			if (!root || !target)
				return target ? target.name : "";
			if (target == root)
				return "";

			var parts = new List<string>();
			Transform t = target;
			while (t && t != root)
			{
				parts.Add(t.name);
				t = t.parent;
			}
			if (t != root)
				return target.name;

			parts.Reverse();
			return string.Join("/", parts.ToArray());
		}

		public static Renderer FindRendererByPath(Transform root, string path)
		{
			if (!root)
				return null;
			Transform t = string.IsNullOrEmpty(path) ? root : root.Find(path);
			if (!t)
				return null;
			SkinnedMeshRenderer smr = t.GetComponent<SkinnedMeshRenderer>();
			if (smr)
				return smr;
			return t.GetComponent<MeshRenderer>();
		}

		public List<Renderer> CollectCharacterRenderers(ChaControl chaCtrl, Transform root)
		{
			var result = new List<Renderer>();
			if (!chaCtrl) return result;

			var seen = new HashSet<Renderer>();

			if (chaCtrl.objClothes != null)
				foreach (GameObject go in chaCtrl.objClothes) Collect(go);
			if (chaCtrl.objAccessory != null)
				foreach (GameObject go in chaCtrl.objAccessory) Collect(go);
			Collect(chaCtrl.objBody);
			Collect(chaCtrl.objHead);
			return result;

			void Collect(GameObject go)
			{
				if (!go) return;
				result.AddRange(go.GetComponentsInChildren<SkinnedMeshRenderer>(true)
					.Where(renderer => renderer.TryGetOwningController(out Object controller) && controller is BlendShapeEditorCharaController ctrl && ctrl == this)
					.Where(seen.Add).Cast<Renderer>());
				result.AddRange(go.GetComponentsInChildren<MeshRenderer>(true)
					.Where(renderer => renderer.TryGetOwningController(out Object controller) && controller is BlendShapeEditorCharaController ctrl && ctrl == this)
					.Where(mr => !mr.GetComponent<SkinnedMeshRenderer>() && mr.name != "_kkse_deform_display" && seen.Add(mr)).Cast<Renderer>());
			}
		}
	}
}
