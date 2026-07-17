using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Verse;

namespace GridCellTemperature.Core
{
	// [EN] Groups individual rooms into vent-merged clusters (MergedRoomGroup, see
	// TemperatureGrid.State.cs) so the async tick can diffuse/leak heat once per merged group
	// instead of per room. Called from worker threads during AsyncSimulationTick; reads only,
	// so it is safe to call concurrently with other read-only access.
	// [KR] 개별 방들을 환풍구로 연결된 그룹(MergedRoomGroup, TemperatureGrid.State.cs 참고)으로
	// 묶어 비동기 틱이 방 단위가 아닌 병합된 그룹 단위로 열을 확산/누출시킬 수 있게 합니다.
	// AsyncSimulationTick 중 워커 스레드에서 호출되며, 읽기 전용이라 다른 읽기 전용 접근과
	// 동시에 호출해도 안전합니다.
	public partial class TemperatureGrid
	{
		/// <summary>
		/// [EN] Builds one MergedRoomGroup per union-find root, aggregating cells, weighted
		/// average temperature, and outdoor-leak strength from vent links crossing to outdoors.
		/// [KR] union-find 루트마다 하나의 MergedRoomGroup을 만들어 셀, 가중 평균 온도, 그리고
		/// 실외로 향하는 환풍구 링크로부터의 누출 강도를 집계합니다.
		/// </summary>
		private List<MergedRoomGroup> BuildVentMergedRoomGroups()
		{
			var groupsByRoot = new Dictionary<int, MergedRoomGroup>();

			foreach (var (roomId, roomTemperature) in _roomTemperatures)
			{
				if (!roomTemperature.IsValid)
				{
					continue;
				}

				var root = _roomUnionParent.ContainsKey(roomId) ? FindRoot(roomId) : roomId;
				if (!groupsByRoot.TryGetValue(root, out var group))
				{
					group = new MergedRoomGroup
					{
						LeakToOutdoor = _outdoorLeakingRoomRoots.Contains(root),
						OutdoorLeakMultiplier = 1f,
					};
					groupsByRoot.Add(root, group);
				}

				group.MemberRoomIds.Add(roomId);
				group.TemperatureOffset += roomTemperature.TemperatureOffset;

				var weight = roomTemperature.Cells.Count;
				var previousCells = group.Cells.Count;
				if (weight > 0)
				{
					if (previousCells <= 0)
					{
						group.Temperature = roomTemperature.Temperature;
					}
					else
					{
						group.Temperature =
							(group.Temperature * previousCells + roomTemperature.Temperature * weight)
							/ (previousCells + weight);
					}
				}

				group.Cells.AddRange(roomTemperature.Cells);
			}

			// Strongest vent multiplier toward outdoor for leaking groups.
			foreach (var link in _ventLinks)
			{
				if (!(link.A.IsOutdoor ^ link.B.IsOutdoor))
				{
					continue;
				}

				var indoorId = link.A.IsOutdoor ? link.B.RoomId : link.A.RoomId;
				if (indoorId < 0)
				{
					continue;
				}

				var root = FindRoot(indoorId);
				if (groupsByRoot.TryGetValue(root, out var group))
				{
					group.OutdoorLeakMultiplier = Mathf.Max(group.OutdoorLeakMultiplier, link.Multiplier);
					group.OutdoorVentCount++;
				}
			}

			return groupsByRoot.Values.ToList();
		}
	}
}
