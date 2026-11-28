// Harmony patches for RimWorld.MapTemperature: redirects fog-of-war visibility checks used by
// the temperature overlay, disables vanilla's own room-equalize/tick logic (superseded by the
// grid simulation), marks the overlay mesh dirty only on topology-affecting spawns, and swaps in
// the mod's own CellBoolDrawer for rendering.
//
// RimWorld.MapTemperature에 대한 Harmony 패치입니다. 온도 오버레이가 사용하는 안개(fog) 가시성
// 체크를 대체하고, 그리드 시뮬레이션이 대신 처리하므로 바닐라의 방 평준화/틱 로직을 비활성화하며,
// 지형에 영향을 주는 스폰에서만 오버레이 메시를 다시 그리도록 표시하고, 렌더링에 모드 전용
// CellBoolDrawer를 사용하도록 교체합니다.

using System.Reflection;
using GridCellTemperature.Core;
using HarmonyLib;
using RimWorld;
using Verse;

namespace GridCellTemperature.Access
{
	/// <summary>
	/// Colors come from the floor currently on screen, not from a simulation scope
	/// that happens to be open while the mesh is rebuilt.
	/// 색은 메시를 다시 만드는 동안 열려 있을 수 있는 시뮬레이션 스코프가 아니라
	/// 지금 화면에 보이는 층에서 가져옵니다.
	/// </summary>
	[HarmonyPatch(typeof(MapTemperature), nameof(MapTemperature.GetCellExtraColor))]
	public static class MapTemperature_GetCellExtraColor
	{
		public static void Prefix()
		{
			LogicalFloorsBridge.SampleViewFloor = true;
		}

		public static void Postfix()
		{
			LogicalFloorsBridge.SampleViewFloor = false;
		}
	}

	[HarmonyPatch(typeof(MapTemperature), nameof(MapTemperature.GetCellBool))]
	public static class MapTemperature_GetCellBool
	{
		private static FieldInfo mapFieldInfo = AccessTools.Field(typeof(MapTemperature), "map");
		public static bool Prefix(MapTemperature __instance, int index, ref bool __result)
		{
			var map = (Map)mapFieldInfo.GetValue(__instance);
			if (LogicalFloorsBridge.IsViewFogged(map, index))
			{
				__result = false;
				return false;
			}

			// Upper floors only color cells that belong to a room on the floor being viewed.
			// Coloring every map cell paints wall and off-floor temperatures, so a cold room
			// does not read as cold and stray hot cells show up as red and orange.
			// 위층은 보고 있는 층의 방 칸만 칠합니다. 맵 전체를 칠하면 벽과 다른 층의
			// 온도가 섞여서, 추운 방이 추워 보이지 않고 엉뚱한 칸이 빨강·주황으로 남습니다.
			__result = TemperatureGrid.DrawsOverlayCell(map, index);
			return false;
		}
	}

	/// <summary>
	/// EN: Vanilla MapTemperatureTick equalizes room temperatures and periodically dirties the
	/// overlay mesh. Both responsibilities are handled elsewhere in this mod (room equalization by
	/// the grid simulation, overlay refresh via <c>MarkTemperatureAsDirty</c> after simulation), so
	/// the whole tick is skipped here to avoid duplicate/conflicting work.
	/// KO: 바닐라의 MapTemperatureTick은 방 온도를 평준화하고 주기적으로 오버레이 메시를 dirty로
	/// 표시합니다. 두 역할 모두 이 모드의 다른 곳에서 처리되므로(방 평준화는 그리드 시뮬레이션이,
	/// 오버레이 갱신은 시뮬레이션 이후 <c>MarkTemperatureAsDirty</c>가 담당) 중복/충돌 작업을
	/// 막기 위해 여기서는 틱 전체를 건너뜁니다.
	/// </summary>
	[HarmonyPatch(typeof(MapTemperature), nameof(MapTemperature.MapTemperatureTick))]
	public static class MapTemperature_MapTemperatureTick
	{
		public static bool Prefix(MapTemperature __instance)
		{
			// Room equalize is handled by the grid simulation.
			// Overlay colors refresh via MarkTemperatureAsDirty after simulation.
			// SetDirty (full mesh rebuild) is only needed for topology changes — see Notify_ThingSpawned.
			return false;
		}
	}

	/// <summary>
	/// EN: Only things that affect regions (e.g. doors, walls) require a full overlay mesh rebuild
	/// via <c>SetDirty</c>; a full rebuild on every spawn would be needlessly expensive since the
	/// grid simulation already keeps per-cell colors fresh.
	/// KO: region에 영향을 주는 오브젝트(문, 벽 등)만 <c>SetDirty</c>를 통한 전체 오버레이 메시
	/// 재생성이 필요합니다. 그리드 시뮬레이션이 이미 셀별 색상을 갱신하고 있으므로, 매 스폰마다
	/// 전체 메시를 다시 만드는 것은 불필요하게 비쌉니다.
	/// </summary>
	[HarmonyPatch(typeof(MapTemperature), nameof(MapTemperature.Notify_ThingSpawned))]
	public static class MapTemperature_Notify_ThingSpawned
	{
		public static bool Prefix(MapTemperature __instance, Thing thing)
		{
			if (thing.def.AffectsRegions)
			{
				__instance.Drawer.SetDirty();
			}

			return false;
		}
	}

	[HarmonyPatch(typeof(MapTemperature), nameof(MapTemperature.Drawer), MethodType.Getter)]
	public static class MapTemperature_Drawer_Getter
	{
		private static FieldInfo drawerIntField = AccessTools.Field(typeof(MapTemperature), "drawerInt");
		private static FieldInfo mapFieldInfo = AccessTools.Field(typeof(MapTemperature), "map");
		public static bool Prefix(MapTemperature __instance, ref CellBoolDrawer __result)
		{
			var drawerInt = (CellBoolDrawer)drawerIntField.GetValue(__instance);
			if (drawerInt == null)
			{
				var map = (Map)mapFieldInfo.GetValue(__instance);
				drawerInt = new TemperatureCellBoolDrawer(__instance, map.Size.x, map.Size.z, 3600);
				drawerIntField.SetValue(__instance, drawerInt);
			}
			__result = drawerInt;
			return false;
		}
	}
}
