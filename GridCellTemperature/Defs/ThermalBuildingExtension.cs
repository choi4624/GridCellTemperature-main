using Verse;

namespace GridCellTemperature.Defs
{
	public class ThermalBuildingExtension : DefModExtension
	{
		public ThermalBuildingRole role;

		/// <summary>
		/// Exchange coefficient while the building is in its regulated state
		/// (door closed, vent on, vacuum field active, barrier present, etc.).
		/// When not regulated, the grid falls back to global air or wall coefficients.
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
				or ThermalBuildingRole.Ventilation
				or ThermalBuildingRole.OverWallThermal
				or ThermalBuildingRole.ThermalBarrier
				or ThermalBuildingRole.ImpassableBuilding
				or ThermalBuildingRole.PassableBuilding;
	}

}
