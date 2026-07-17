// Harmony patches that hook the Map/World lifecycle. Bodies live in HarmonyPatches so the same
// entry points can be invoked from simulation tests without Harmony.
//
// Map/World 생명주기 Harmony 패치입니다. 본문은 HarmonyPatches에 두어, Harmony 없이도
// 시뮬레이션 테스트에서 같은 진입점을 호출할 수 있습니다.

using HarmonyLib;
using RimWorld.Planet;
using Verse;

namespace GridCellTemperature.Access
{
	[HarmonyPatch(typeof(Map), nameof(Map.ConstructComponents))]
	public static class Map_ConstructComponents
	{
		public static void Postfix(Map __instance) => HarmonyPatches.OnMapConstructed(__instance);
	}

	[HarmonyPatch(typeof(Map), nameof(Map.ExposeData))]
	public static class Map_ExposeComponents
	{
		public static void Postfix(Map __instance) => HarmonyPatches.OnMapExposeData(__instance);
	}

	[HarmonyPatch(typeof(Map), nameof(Map.FinalizeInit))]
	public static class Map_FinalizeInit
	{
		public static void Postfix(Map __instance) => HarmonyPatches.OnMapFinalizeInit(__instance);
	}

	[HarmonyPatch(typeof(Map), nameof(Map.Dispose))]
	public static class Map_Dispose
	{
		public static void Postfix(Map __instance) => HarmonyPatches.OnMapDisposed(__instance);
	}

	[HarmonyPatch(typeof(World), "WorldTick")]
	public static class World_WorldTick
	{
		public static void Postfix(World __instance) => HarmonyPatches.OnWorldTick();
	}
}
