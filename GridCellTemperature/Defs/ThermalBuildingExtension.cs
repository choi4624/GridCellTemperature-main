using Verse;

namespace GridCellTemperature.Defs
{
	public class ThermalBuildingExtension : DefModExtension
	{
		public ThermalBuildingRole role;

		/// <summary>Open-door exchange coefficient. Defaults to 1 when not set in XML.</summary>
		public float doorOpenExchangeCoeff = 1f;

		/// <summary>Closed-door exchange coefficient. Required for Door role in patch XML.</summary>
		public float doorClosedExchangeCoeff = -1f;

		/// <summary>Exchange when vacuum-passable building is active (powered field open, etc.).</summary>
		public float vacuumPassableExchangeCoeff;

		/// <summary>Exchange when vacuum-passable building is inactive. Omit or set negative to block exchange.</summary>
		public float vacuumPassableExchangeCoeffOff = -1f;

		/// <summary>Required for Ventilation and OverWallThermal. Applied when the building is on/active.</summary>
		public float thermalExchangeCoeff;

		/// <summary>Wall-cell conductivity override for ThermalBarrier (0 = near-perfect block).</summary>
		public float wallThermalCoeff;

		/// <summary>Heating output per second at full operation (Heating role).</summary>
		public float heatingPerSecond;

		/// <summary>Cooling output per second at full operation (Cooling role). Stored as a positive value.</summary>
		public float coolingPerSecond;

		public const float DefaultDoorClosedExchangeCoeff = 0.25f;

		public float ResolvedDoorClosedExchangeCoeff =>
			doorClosedExchangeCoeff >= 0f ? doorClosedExchangeCoeff : DefaultDoorClosedExchangeCoeff;

		public float? ResolvedVacuumPassableExchangeCoeffOff =>
			vacuumPassableExchangeCoeffOff >= 0f ? vacuumPassableExchangeCoeffOff : null;

		public bool RequiresThermalExchangeCoeff =>
			role is ThermalBuildingRole.Ventilation or ThermalBuildingRole.OverWallThermal;
	}

}
