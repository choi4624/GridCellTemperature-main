using HarmonyLib;
using RimWorld;
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Verse;

namespace GridCellTemperature.Core
{
	/// <summary>
	/// EN: Per-cell temperature overlay drawer. Marks color dirty when the grid sim finishes,
	/// then patches vertex colors without a full mesh rebuild when possible. Skip all mesh work
	/// while the temperature overlay is hidden to avoid wasting main-thread CPU.
	/// KO: 셀 단위 온도 오버레이 드로어입니다. 격자 시뮬이 끝나면 색상 dirty만 표시하고,
	/// 가능하면 메시 전체 재생성 없이 정점 색만 갱신합니다. 온도 오버레이가 꺼져 있을 때는
	/// 메시 작업을 건너뛰어 메인 스레드 CPU 낭비를 막습니다.
	/// </summary>
	public class TemperatureCellBoolDrawer : CellBoolDrawer
	{
		private bool _isDirtyTemperatureValues = false;

		private static readonly FieldInfo MeshesField = AccessTools.Field(typeof(CellBoolDrawer), "meshes");
		private static readonly FieldInfo MapSizeXField = AccessTools.Field(typeof(CellBoolDrawer), "mapSizeX");
		private static readonly FieldInfo MapSizeZField = AccessTools.Field(typeof(CellBoolDrawer), "mapSizeZ");
		private static readonly FieldInfo CellBoolGetterField = AccessTools.Field(typeof(CellBoolDrawer), "cellBoolGetter");
		private static readonly FieldInfo ExtraColorGetterField = AccessTools.Field(typeof(CellBoolDrawer), "extraColorGetter");
		private static readonly FieldInfo DirtyField = AccessTools.Field(typeof(CellBoolDrawer), "dirty");

		// RimWorld 1.6+: working buffers are static on CellBoolDrawer
		private static readonly FieldInfo VertsField = AccessTools.Field(typeof(CellBoolDrawer), "verts");
		private static readonly FieldInfo TrisField = AccessTools.Field(typeof(CellBoolDrawer), "tris");
		private static readonly FieldInfo ColorsField = AccessTools.Field(typeof(CellBoolDrawer), "colors");

		private static readonly MethodInfo FinalizeWorkingDataIntoMeshMethod =
			AccessTools.Method(typeof(CellBoolDrawer), "FinalizeWorkingDataIntoMesh");
		private static readonly MethodInfo CreateMaterialIfNeededMethod =
			AccessTools.Method(typeof(CellBoolDrawer), "CreateMaterialIfNeeded");

		private (int meshIndex, int colorIndex)[] _indexToColorIndex;
		private int _drawnFloor = int.MinValue;

		private struct OverlayCell
		{
			internal int Index;
			internal int MeshIndex;
			internal int ColorIndex;
			internal float Temperature;
		}

		private static readonly AccessTools.FieldRef<CellBoolDrawer, List<Mesh>> MeshesRef =
			AccessTools.FieldRefAccess<CellBoolDrawer, List<Mesh>>("meshes");
		private static readonly AccessTools.FieldRef<CellBoolDrawer, Func<int, Color>> ExtraColorRef =
			AccessTools.FieldRefAccess<CellBoolDrawer, Func<int, Color>>("extraColorGetter");
		private static readonly AccessTools.FieldRef<CellBoolDrawer, bool> DirtyRef =
			AccessTools.FieldRefAccess<CellBoolDrawer, bool>("dirty");
		private static readonly AccessTools.FieldRef<MapTemperature, Map> MapTemperatureMap =
			AccessTools.FieldRefAccess<MapTemperature, Map>("map");
		private static readonly Func<MapTemperature, float, Color> ColorForTemperature =
			AccessTools.MethodDelegate<Func<MapTemperature, float, Color>>(
				AccessTools.Method(typeof(MapTemperature), "GetColorForTemperature"));

		private readonly MapTemperature _mapTemperature;
		private OverlayCell[] _overlayCells;
		private Color32[][] _meshColors;
		private Mesh[] _cachedMeshes;
		private bool[] _meshChanged;
		private bool _overlayCacheValid;

		/// <summary>
		/// The overlay mesh is one list of cells. Switching floors changes which cells exist,
		/// so the mesh has to be rebuilt or the previous floor's hot and cold colors stay put.
		/// 오버레이 메시는 칸 목록이 하나입니다. 층을 바꾸면 존재하는 칸이 달라지므로
		/// 메시를 다시 만들어야 이전 층의 냉온 색이 그대로 남지 않습니다.
		/// </summary>
		public void NoteViewFloor()
		{
			var map = Find.CurrentMap;
			if (map == null || !LogicalFloorsBridge.UsePerFloorTemperature(map))
			{
				return;
			}

			var floor = LogicalFloorsBridge.ViewFloor(map);
			if (floor == _drawnFloor)
			{
				return;
			}

			_drawnFloor = floor;
			SetDirty();
		}

		public TemperatureCellBoolDrawer(ICellBoolGiver giver, int mapSizeX, int mapSizeZ, float opacity = 0.33F) : base(giver, mapSizeX, mapSizeZ, opacity)
		{
			_mapTemperature = giver as MapTemperature;
		}

		public TemperatureCellBoolDrawer(ICellBoolGiver giver, int mapSizeX, int mapSizeZ, int renderQueue, float opacity = 0.33F) : base(giver, mapSizeX, mapSizeZ, renderQueue, opacity)
		{
			_mapTemperature = giver as MapTemperature;
		}

		public TemperatureCellBoolDrawer(Func<int, bool> cellBoolGetter, Func<Color> colorGetter, Func<int, Color> extraColorGetter, int mapSizeX, int mapSizeZ, float opacity = 0.33F) : base(cellBoolGetter, colorGetter, extraColorGetter, mapSizeX, mapSizeZ, opacity)
		{
		}

		public TemperatureCellBoolDrawer(Func<int, bool> cellBoolGetter, Func<Color> colorGetter, Func<int, Color> extraColorGetter, int mapSizeX, int mapSizeZ, int renderQueue, float opacity = 0.33F) : base(cellBoolGetter, colorGetter, extraColorGetter, mapSizeX, mapSizeZ, renderQueue, opacity)
		{
		}

		/// <summary>
		/// EN: Cheap flag set after each simulation tick. Actual SetColors runs only when the overlay is visible.
		/// KO: 시뮬 틱마다 올리는 가벼운 플래그입니다. 실제 SetColors는 오버레이가 보일 때만 실행됩니다.
		/// </summary>
		public void MarkTemperatureAsDirty()
		{
			_isDirtyTemperatureValues = true;
		}

		/// <summary>
		/// Bumped after every simulation tick. With Logical Floors each floor owns its own
		/// MapTemperature and so its own drawer, but the sim only knew the ground one. Every
		/// drawer compares this stamp itself, so an upper floor's colors keep refreshing.
		/// 시뮬 틱마다 올라가는 번호입니다. Logical Floors에서는 층마다 MapTemperature와
		/// 드로어가 따로 있는데 시뮬은 지상 것만 알고 있었습니다. 각 드로어가 이 번호를 직접
		/// 비교하므로 위층 색도 계속 갱신됩니다.
		/// </summary>
		internal static int SimulationStamp;

		private int _seenStamp = -1;

		/// <summary>
		/// EN: TemperatureUpdate calls this every frame; skip mesh work when the overlay is hidden.
		/// Keep the dirty flag so colors refresh on the first visible frame after the overlay is toggled on.
		/// KO: TemperatureUpdate가 매 프레임 호출합니다. 오버레이가 꺼져 있으면 메시 작업을 건너뛰고,
		/// dirty 플래그는 유지해 다시 켤 때 첫 프레임에 색이 갱신되게 합니다.
		/// </summary>
		public void TemperatureCellBoolDrawer_CellBoolDrawerUpdate()
		{
			if (_seenStamp != SimulationStamp)
			{
				_seenStamp = SimulationStamp;
				_isDirtyTemperatureValues = true;
			}

			if (!_isDirtyTemperatureValues || _indexToColorIndex == null)
			{
				return;
			}

			if (!Find.PlaySettings.showTemperatureOverlay || Find.ScreenshotModeHandler.Active)
			{
				return;
			}

			if (DirtyRef(this))
			{
				return;
			}

			_isDirtyTemperatureValues = false;

			var meshes = MeshesRef(this);
			if (!IsOverlayCacheValid(meshes))
			{
				BuildOverlayCache(meshes);
			}

			var extraColorGetter = ExtraColorRef(this);
			float[] temperatures = null;
			if (_mapTemperature != null)
			{
				var map = MapTemperatureMap(_mapTemperature);
				var previous = LogicalFloorsBridge.SampleViewFloor;
				TemperatureGrid grid;
				LogicalFloorsBridge.SampleViewFloor = true;
				try
				{
					grid = TemperatureGrid.GetTemperatureGrid(map);
				}
				finally
				{
					LogicalFloorsBridge.SampleViewFloor = previous;
				}

				if (grid != null)
				{
					temperatures = grid.PublishedTemperatures;
				}
			}

			var cells = _overlayCells;
			var meshColors = _meshColors;
			var changed = _meshChanged;
			Array.Clear(changed, 0, changed.Length);

			float lastTemperature = float.NaN;
			Color32 lastColor = default;
			bool hasLastColor = false;

			for (var n = 0; n < cells.Length; n++)
			{
				ref var cell = ref cells[n];
				Color32 color;
				if (temperatures != null && (uint)cell.Index < (uint)temperatures.Length)
				{
					var temperature = temperatures[cell.Index];
					if (temperature == cell.Temperature)
					{
						continue;
					}

					if (hasLastColor && temperature == lastTemperature)
					{
						color = lastColor;
					}
					else
					{
						color = ColorForTemperature(_mapTemperature, temperature);
						lastTemperature = temperature;
						lastColor = color;
						hasLastColor = true;
					}
					cell.Temperature = temperature;
				}
				else
				{
					color = extraColorGetter(cell.Index);
					cell.Temperature = float.NaN;
				}

				var list = meshColors[cell.MeshIndex];
				var colorIndex = cell.ColorIndex;
				if (list[colorIndex].Equals(color))
				{
					continue;
				}

				list[colorIndex] = color;
				list[colorIndex + 1] = color;
				list[colorIndex + 2] = color;
				list[colorIndex + 3] = color;
				changed[cell.MeshIndex] = true;
			}

			for (var i = 0; i < meshes.Count; i++)
			{
				if (changed[i])
				{
					meshes[i].SetColors(meshColors[i]);
				}
			}
		}

		private bool IsOverlayCacheValid(List<Mesh> meshes)
		{
			if (!_overlayCacheValid || _cachedMeshes.Length != meshes.Count)
			{
				return false;
			}

			for (var i = 0; i < meshes.Count; i++)
			{
				if (!ReferenceEquals(_cachedMeshes[i], meshes[i]))
				{
					return false;
				}
			}
			return true;
		}

		private void BuildOverlayCache(List<Mesh> meshes)
		{
			var count = 0;
			for (var i = 0; i < _indexToColorIndex.Length; i++)
			{
				if (_indexToColorIndex[i].meshIndex >= 0)
				{
					count++;
				}
			}

			var cells = new OverlayCell[count];
			var n = 0;
			for (var i = 0; i < _indexToColorIndex.Length; i++)
			{
				var (meshIndex, colorIndex) = _indexToColorIndex[i];
				if (meshIndex < 0)
				{
					continue;
				}

				cells[n++] = new OverlayCell
				{
					Index = i,
					MeshIndex = meshIndex,
					ColorIndex = colorIndex,
					Temperature = float.NaN
				};
			}

			var meshColors = new Color32[meshes.Count][];
			var cachedMeshes = new Mesh[meshes.Count];
			for (var i = 0; i < meshes.Count; i++)
			{
				cachedMeshes[i] = meshes[i];
				meshColors[i] = meshes[i].colors32;
			}

			_overlayCells = cells;
			_meshColors = meshColors;
			_cachedMeshes = cachedMeshes;
			_meshChanged = new bool[meshes.Count];
			_overlayCacheValid = true;
		}

		/// <summary>
		/// EN: Full mesh rebuild (topology change). Uses RimWorld 1.6 static working buffers on CellBoolDrawer.
		/// KO: 토폴로지 변경 시 전체 메시 재생성입니다. RimWorld 1.6의 CellBoolDrawer static 작업 버퍼를 사용합니다.
		/// </summary>
		public void TemperatureCellBoolDrawer_RegenerateMesh()
		{
			_overlayCacheValid = false;
			var mapSizeX = (int)MapSizeXField.GetValue(this);
			var mapSizeZ = (int)MapSizeZField.GetValue(this);

			if (_indexToColorIndex == null || _indexToColorIndex.Length != mapSizeX * mapSizeZ)
			{
				_indexToColorIndex = new (int meshIndex, int colorIndex)[mapSizeX * mapSizeZ];
			}

			var meshes = (List<Mesh>)MeshesField.GetValue(this);
			var verts = (List<Vector3>)VertsField.GetValue(null);
			var colors = (List<Color>)ColorsField.GetValue(null);
			var tris = (List<int>)TrisField.GetValue(null);

			verts.Clear();
			tris.Clear();
			colors.Clear();

			for (int i = 0; i < meshes.Count; i++)
			{
				meshes[i].Clear();
			}

			int meshIndex = 0;
			int cellsInMesh = 0;
			if (meshes.Count < meshIndex + 1)
			{
				var mesh = new Mesh { name = "CellBoolDrawer" };
				meshes.Add(mesh);
			}

			var cellBoolGetter = (Func<int, bool>)CellBoolGetterField.GetValue(this);
			var extraColorGetter = (Func<int, Color>)ExtraColorGetterField.GetValue(this);

			Mesh currentMesh = meshes[meshIndex];
			var cellRect = new CellRect(0, 0, mapSizeX, mapSizeZ);
			float y = AltitudeLayer.MapDataOverlay.AltitudeFor();
			bool careAboutVertexColors = false;

			for (int x = cellRect.minX; x <= cellRect.maxX; x++)
			{
				for (int z = cellRect.minZ; z <= cellRect.maxZ; z++)
				{
					int index = CellIndicesUtility.CellToIndex(x, z, mapSizeX);
					if (!cellBoolGetter(index))
					{
						_indexToColorIndex[index] = (-1, -1);
						continue;
					}

					verts.Add(new Vector3(x, y, z));
					verts.Add(new Vector3(x, y, z + 1));
					verts.Add(new Vector3(x + 1, y, z + 1));
					verts.Add(new Vector3(x + 1, y, z));

					_indexToColorIndex[index] = (meshIndex, colors.Count);

					Color color = extraColorGetter(index);
					colors.Add(color);
					colors.Add(color);
					colors.Add(color);
					colors.Add(color);
					if (color != Color.white)
					{
						careAboutVertexColors = true;
					}

					int count = verts.Count;
					tris.Add(count - 4);
					tris.Add(count - 3);
					tris.Add(count - 2);
					tris.Add(count - 4);
					tris.Add(count - 2);
					tris.Add(count - 1);
					cellsInMesh++;

					if (cellsInMesh >= 16383)
					{
						FinalizeWorkingDataIntoMeshMethod.Invoke(this, new object[] { currentMesh });
						meshIndex++;
						if (meshes.Count < meshIndex + 1)
						{
							meshes.Add(new Mesh { name = "CellBoolDrawer" });
						}

						currentMesh = meshes[meshIndex];
						cellsInMesh = 0;
					}
				}
			}

			FinalizeWorkingDataIntoMeshMethod.Invoke(this, new object[] { currentMesh });
			CreateMaterialIfNeededMethod.Invoke(this, new object[] { careAboutVertexColors });

			DirtyField.SetValue(this, false);
			_isDirtyTemperatureValues = false;
		}
	}
}
