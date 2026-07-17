// Index for the Temperature/ partials. Sits beside the folder (same pattern as
// Access/HarmonyPatches.cs next to Access/Patches/) so it sorts as a peer entry point, not
// buried among TemperatureGrid.*.cs by alphabetical order.
//
// Temperature/ partial 인덱스입니다. Access/HarmonyPatches.cs가 Patches/ 옆에 있는 것과 같이
// 폴더 옆에 두어, TemperatureGrid.*.cs 알파벳 정렬에 묻히지 않고 동등한 진입점으로 보이게 합니다.

using System;

namespace GridCellTemperature.Core
{
	/// <summary>
	/// EN: Area map for the per-map temperature simulation. Prefer these entry points from tests:
	/// <see cref="TemperatureGrid.RunTemperatureSimulation"/> (or
	/// <c>HarmonyPatches.RunScheduledSimulation</c>). Do not expect Harmony patch classes to drive
	/// logic by themselves.
	/// KR: 맵별 온도 시뮬레이션 영역 지도입니다. 테스트에서는
	/// <see cref="TemperatureGrid.RunTemperatureSimulation"/>(또는
	/// <c>HarmonyPatches.RunScheduledSimulation</c>)을 쓰세요. Harmony 패치 클래스만으로 로직이
	/// 돌아가지는 않습니다.
	/// </summary>
	public static class TemperatureAreas
	{
		public static readonly Type Grid = typeof(TemperatureGrid);

		/// <summary>Temperature/TemperatureGrid.State.cs — fields, nested types, constructor.</summary>
		public static class State
		{
			public static readonly string GetTemperatureGrid = nameof(TemperatureGrid.GetTemperatureGrid);
			public static readonly string TemperatureGrids = nameof(TemperatureGrid.temperatureGrids);
		}

		/// <summary>
		/// Temperature/TemperatureGrid.Lifecycle.cs — finalize seed, expose/save, static kickoff.
		/// Thread: <see cref="TemperatureGrid.RunTemperatureSimulation"/> on main thread.
		/// </summary>
		public static class Lifecycle
		{
			public static readonly string OnFinalizeInit = nameof(TemperatureGrid.OnFinalizeInit);
			public static readonly string ExposeData = nameof(TemperatureGrid.ExposeData);
			public static readonly string RunTemperatureSimulation = nameof(TemperatureGrid.RunTemperatureSimulation);
		}

		/// <summary>Temperature/TemperatureGrid.Query.cs — cell/room reads, YaOpt-safe cache.</summary>
		public static class Query
		{
			public static readonly string GetTemperature = nameof(TemperatureGrid.GetTemperature);
			public static readonly string GetRoomAverageTemperature = nameof(TemperatureGrid.GetRoomAverageTemperature);
			public static readonly string SetRoomAverageTemperature = nameof(TemperatureGrid.SetRoomAverageTemperature);
			public static readonly string InvalidateRoomTemperatureReadCache = nameof(TemperatureGrid.InvalidateRoomTemperatureReadCache);
		}

		/// <summary>Temperature/TemperatureGrid.Heat.cs — PushHeat and coefficient registration.</summary>
		public static class Heat
		{
			public static readonly string PushHeat = nameof(TemperatureGrid.PushHeat);
			public static readonly string RegisterThermalSource = nameof(TemperatureGrid.RegisterThermalSource);
			public static readonly string RegisterVent = nameof(TemperatureGrid.RegisterVent);
			public static readonly string SetVentilationCell = nameof(TemperatureGrid.SetVentilationCell);
			public static readonly string SetThermalExchange = nameof(TemperatureGrid.SetThermalExchange);
			public static readonly string SetWallThermalCoeff = nameof(TemperatureGrid.SetWallThermalCoeff);
		}

		/// <summary>
		/// Temperature/TemperatureGrid.Simulation.cs — Pre then Async drivers (protected).
		/// Tests should call <see cref="Lifecycle.RunTemperatureSimulation"/>.
		/// </summary>
		public static class Simulation
		{
			public const string PreSimulationTick = "PreSimulationTick";
			public const string AsyncSimulationTick = "AsyncSimulationTick";
		}

		/// <summary>Temperature/TemperatureGrid.Vents.cs — vent links / union-find.</summary>
		public static class Vents
		{
			public const string File = "Temperature/TemperatureGrid.Vents.cs";
		}

		/// <summary>Temperature/TemperatureGrid.Rooms.cs — merged room groups.</summary>
		public static class Rooms
		{
			public const string File = "Temperature/TemperatureGrid.Rooms.cs";
		}

		/// <summary>Temperature/TemperatureGrid.Diffusion.cs — cell diffusion.</summary>
		public static class Diffusion
		{
			public const string File = "Temperature/TemperatureGrid.Diffusion.cs";
		}

		/// <summary>Temperature/TemperatureGrid.Outdoor.cs — outdoor heat reservoir.</summary>
		public static class Outdoor
		{
			public const string File = "Temperature/TemperatureGrid.Outdoor.cs";
		}

		/// <summary>Temperature/TemperatureGrid.Display.cs — UI string / diagnostics.</summary>
		public static class Display
		{
			public static readonly string GetTemperatureString = nameof(TemperatureGrid.GetTemperatureString);
		}
	}
}
