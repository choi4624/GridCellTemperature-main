using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Verse;

namespace GridCellTemperature.Core
{
	// [EN] Vent topology: rebuilding vent links each tick, classifying link endpoints as
	// indoor/outdoor, and union-find bookkeeping used to merge rooms connected by vents.
	// Runs during PreSimulationTick on the main thread, before any worker threads are spawned.
	// [KR] 환풍구 위상 구조를 담당합니다: 매 틱 환풍구 링크 재구성, 링크 양 끝이 실내/실외인지
	// 분류, 그리고 환풍구로 연결된 방을 합치기 위한 union-find 처리를 포함합니다. 워커 스레드가
	// 생성되기 전, PreSimulationTick 중 메인 스레드에서 실행됩니다.
	public partial class TemperatureGrid
	{
		// [EN] Vents currently held closed by their thermostat (rebuilt every sim tick).
		// [KR] 온도 조절에 의해 현재 닫혀 있는 환풍구 (매 시뮬레이션 틱마다 재계산).
		private readonly HashSet<Building> _thermostatClosedVents = new HashSet<Building>();

		/// <summary>
		/// [EN] True if this vent is thermostat-controlled and currently closed by its target temperature.
		/// [KR] 이 환풍구가 목표 온도 조절에 의해 현재 닫혀 있는지 여부입니다.
		/// </summary>
		public bool IsThermostatClosed(Building building) => _thermostatClosedVents.Contains(building);

		/// <summary>
		/// [EN] Recomputes all vent links from currently registered vent buildings, unions rooms
		/// connected by indoor-indoor links, and tracks which room roots leak to the outdoors.
		/// [KR] 등록된 모든 환풍구 건물로부터 링크를 다시 계산하고, 실내-실내 링크로 연결된
		/// 방들을 합치며, 실외로 누출되는 방의 루트를 추적합니다.
		/// </summary>
		private void RebuildVentLinks()
		{
			_ventLinks.Clear();
			_roomUnionParent.Clear();
			_outdoorLeakingRoomRoots.Clear();
			_thermostatClosedVents.Clear();

			_ventBuildings.RemoveWhere(b => b == null || !b.Spawned);

			foreach (var building in _ventBuildings)
			{
				if (!ThermalBuildingUtil.IsVentilationActive(building))
				{
					continue;
				}

				if (!TryBuildVentLink(building, out var link))
				{
					continue;
				}

				_ventLinks.Add(link);

				if (!link.A.IsOutdoor && !link.B.IsOutdoor
				    && link.A.IsValid && link.B.IsValid
				    && link.A.RoomId != link.B.RoomId)
				{
					UnionRooms(link.A.RoomId, link.B.RoomId);
				}
				else if (link.A.IsOutdoor ^ link.B.IsOutdoor)
				{
					var indoorId = link.A.IsOutdoor ? link.B.RoomId : link.A.RoomId;
					if (indoorId >= 0)
					{
						_outdoorLeakingRoomRoots.Add(FindRoot(indoorId));
					}
				}
			}

			// Re-root outdoor leak set after unions so every merged indoor room is covered.
			if (_outdoorLeakingRoomRoots.Count > 0)
			{
				var leaking = _outdoorLeakingRoomRoots.ToList();
				_outdoorLeakingRoomRoots.Clear();
				foreach (var roomId in leaking)
				{
					_outdoorLeakingRoomRoots.Add(FindRoot(roomId));
				}
			}
		}

		private bool TryBuildVentLink(Building building, out VentLink link)
		{
			link = default;
			var map = building.Map;
			if (map == null)
			{
				return false;
			}

			var facing = building.Rotation.FacingCell;
			IntVec3? sideA = null;
			IntVec3? sideB = null;

			foreach (var cell in building.OccupiedRect())
			{
				var a = cell + facing;
				var b = cell - facing;
				if (a.InBounds(map) && a.GetEdifice(map) == null)
				{
					sideA ??= a;
				}

				if (b.InBounds(map) && b.GetEdifice(map) == null)
				{
					sideB ??= b;
				}
			}

			if (!sideA.HasValue || !sideB.HasValue)
			{
				return false;
			}

			// [EN] Temperature-controlled vents (any mod or vanilla opt-in) only link while the thermostat is open.
			// [KR] 온도 조절 환풍구(모드 환풍구 또는 바닐라 옵트인)는 온도 조절이 열려 있을 때만 링크합니다.
			if (ThermalBuildingUtil.TryEvaluateThermostat(
				    building, GetTemperature(sideA.Value), GetTemperature(sideB.Value), out var thermostatOpen)
			    && !thermostatOpen)
			{
				_thermostatClosedVents.Add(building);
				return false;
			}

			link = new VentLink
			{
				Building = building,
				A = ClassifyEndpoint(sideA.Value),
				B = ClassifyEndpoint(sideB.Value),
				Multiplier = Settings.ventExchangeCoeff.Value,
			};
			return link.A.IsValid && link.B.IsValid;
		}

		private VentEndpoint ClassifyEndpoint(IntVec3 cell)
		{
			var room = LogicalFloorsBridge.RoomOnFloor(_map, _floor, cell);
			if (room == null)
			{
				return new VentEndpoint
				{
					Cell = cell,
					RoomId = -1,
					IsOutdoor = true,
					IsValid = true,
				};
			}

			var outdoor = room.UsesOutdoorTemperature || room.PsychologicallyOutdoors;
			return new VentEndpoint
			{
				Cell = cell,
				RoomId = outdoor ? -1 : room.ID,
				IsOutdoor = outdoor,
				IsValid = true,
			};
		}

		private int FindRoot(int roomId)
		{
			if (!_roomUnionParent.TryGetValue(roomId, out var parent))
			{
				_roomUnionParent[roomId] = roomId;
				return roomId;
			}

			if (parent == roomId)
			{
				return roomId;
			}

			var root = FindRoot(parent);
			_roomUnionParent[roomId] = root;
			return root;
		}

		private void UnionRooms(int a, int b)
		{
			var rootA = FindRoot(a);
			var rootB = FindRoot(b);
			if (rootA != rootB)
			{
				_roomUnionParent[rootB] = rootA;
			}
		}

		private void ApplyOutdoorOutdoorVentTransfers()
		{
			var temps = CurrentTemperatures;
			var mapSizeX = _map.Size.x;
			var roomCoeff = Settings.roomDiffusivity.Value;

			foreach (var link in _ventLinks)
			{
				if (!link.A.IsOutdoor || !link.B.IsOutdoor)
				{
					continue;
				}

				var indexA = CellIndicesUtility.CellToIndex(link.A.Cell, mapSizeX);
				var indexB = CellIndicesUtility.CellToIndex(link.B.Cell, mapSizeX);
				var tempA = temps[indexA];
				var tempB = temps[indexB];
				var d = tempA - tempB;
				if (Mathf.Abs(d) < 0.0001f)
				{
					continue;
				}

				var rate = Mathf.Clamp01(roomCoeff * Mathf.Max(0f, link.Multiplier) * VacuumOutdoorMultiplier);
				var transfer = d * 0.5f * rate;
				temps[indexA] -= transfer;
				temps[indexB] += transfer;
			}
		}
	}
}
