using System;
using GridCellTemperature.Core;
using HarmonyLib;
using Verse;

namespace GridCellTemperature.Access
{
	// Vanilla heat pushers call GenTemperature.PushHeat with only a cell. Without a floor
	// scope that heat, and the ambient read that decides whether to push, follow the floor
	// on screen instead of the floor the building stands on. Scope the whole comp tick to
	// the building's floor. Ground-only and non-Logical-Floors maps get null and no change.
	// 바닐라 열원은 칸만 넘겨 열을 넣습니다. 층 스코프가 없으면 그 열과 밀어내기 판단용 주변 온도가
	// 화면에 보이는 층을 따릅니다. 열원 컴포넌트 틱 전체를 건물이 선 층으로 맞춥니다.
	[HarmonyPatch(typeof(CompHeatPusher), nameof(CompHeatPusher.CompTick))]
	public static class CompHeatPusher_CompTick
	{
		public static void Prefix(CompHeatPusher __instance, out IDisposable __state)
		{
			__state = LogicalFloorsBridge.EnterThingFloor(__instance.parent);
		}

		public static void Postfix(IDisposable __state)
		{
			__state?.Dispose();
		}
	}

	[HarmonyPatch(typeof(CompHeatPusher), nameof(CompHeatPusher.CompTickRare))]
	public static class CompHeatPusher_CompTickRare
	{
		public static void Prefix(CompHeatPusher __instance, out IDisposable __state)
		{
			__state = LogicalFloorsBridge.EnterThingFloor(__instance.parent);
		}

		public static void Postfix(IDisposable __state)
		{
			__state?.Dispose();
		}
	}
}
