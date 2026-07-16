using Verse;

namespace GridCellTemperature.Defs
{
	public class ThermalBuildingExtension : DefModExtension
	{
		public ThermalBuildingRole role;

		/// <summary>
		/// Base exchange coefficient from XML. For vent-like roles, the vent setting scales this value.
		/// </summary>
		public float thermalExchangeCoeff = -1f;

		/// <summary>Heating output per second at full operation (Heating role).</summary>
		public float heatingPerSecond;

		/// <summary>Cooling output per second at full operation (Cooling role). Stored as a positive value.</summary>
		public float coolingPerSecond;

		public bool HasThermalExchangeCoeff => thermalExchangeCoeff >= 0f;

		public bool RequiresThermalExchangeCoeff =>
			role is ThermalBuildingRole.Door
				or ThermalBuildingRole.VacuumPassable
				or ThermalBuildingRole.VacuumBarrier
				or ThermalBuildingRole.Ventilation
				or ThermalBuildingRole.OverWallThermal
				or ThermalBuildingRole.ThermalBarrier
				or ThermalBuildingRole.ImpassableBuilding
				or ThermalBuildingRole.PassableBuilding;
	}

}
