namespace GridCellTemperature.Defs
{
	/// <summary>
	/// How a building participates in grid-cell temperature simulation.
	/// </summary>
	public enum ThermalBuildingRole
	{
		/// <summary>Standard door: fixed exchange when open (default 1) or closed.</summary>
		Door,

		/// <summary>Passable vacuum barrier (e.g. animal flap). Separate from normal doors.</summary>
		VacuumPassable,

		/// <summary>Powered vac barrier: blocks vacuum/heat when on, exchanges when off.</summary>
		VacuumBarrier,

		/// <summary>Vent or other flick-switch ventilation. Requires thermalExchangeCoeff in XML.</summary>
		Ventilation,

		/// <summary>Wall-mounted vent/cooler: uses thermalExchangeCoeff instead of wall conductivity on this cell.</summary>
		OverWallThermal,

		/// <summary>Heating source (radiator, heater). Uses heatingPerSecond when active.</summary>
		Heating,

		/// <summary>Cooling source (fan, A/C). Uses coolingPerSecond when active.</summary>
		Cooling,

		/// <summary>Airtight impassable barrier. Uses thermalExchangeCoeff on occupied wall cells.</summary>
		ThermalBarrier,

		/// <summary>Auto: impassable non-wall structure (machines, large fixtures).</summary>
		ImpassableBuilding,

		/// <summary>Auto: passable building without a dedicated vent role.</summary>
		PassableBuilding,
	}

}
