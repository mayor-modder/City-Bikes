using System.Collections.Generic;
using Game.Buildings;
using Game.City;
using Game.Common;
using Game.Companies;
using Game.Economy;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace Bikeshareprototype;

public partial class BikeshareProbeSystem
{
    private bool _stationUpkeepQueriesCreated;
    private EntityQuery _stationEconomyParameters;
    private EntityQuery _stationServiceBudgets;

    // Sample from the provider tick after tracked jobs have completed. The rate mirrors the
    // native service budget for extant station accounts, including disabled building upkeep
    // and wages. It is an attribution estimate since treasury posting is rounded citywide.
    private long NativeStationUpkeepPerMonth()
    {
        if (_stations.Count == 0) return 0;
        if (!_stationUpkeepQueriesCreated)
        {
            _stationEconomyParameters = GetEntityQuery(ComponentType.ReadOnly<EconomyParameterData>());
            _stationServiceBudgets = GetEntityQuery(ComponentType.ReadOnly<ServiceBudgetData>());
            _stationUpkeepQueriesCreated = true;
        }

        var citySystem = World.GetExistingSystemManaged<CitySystem>();
        var resourceSystem = World.GetExistingSystemManaged<ResourceSystem>();
        if (citySystem == null || resourceSystem == null || !Live(citySystem.City) ||
            !EntityManager.HasBuffer<CityModifier>(citySystem.City) ||
            !_stationEconomyParameters.TryGetSingleton<EconomyParameterData>(out var economyParameters) ||
            !_stationServiceBudgets.TryGetSingletonBuffer<ServiceBudgetData>(out var budgets, isReadOnly: true))
            return 0;

        var resourcePrefabs = resourceSystem.GetPrefabs();
        var resourceData = GetComponentLookup<ResourceData>(true);
        var moneyPrice = EconomyUtils.GetMarketPrice(Resource.Money, resourcePrefabs, ref resourceData);
        var modifiers = EntityManager.GetBuffer<CityModifier>(citySystem.City, isReadOnly: true);
        var prefabUpkeep = GetBufferLookup<ServiceUpkeepData>(true);
        var installedUpgrades = GetBufferLookup<InstalledUpgrade>(true);
        var prefabReferences = GetComponentLookup<PrefabRef>(true);
        var serviceUsage = GetComponentLookup<ServiceUsage>(true);
        var employees = GetBufferLookup<Employee>(true);
        var moneyByService = new Dictionary<Entity, long>();
        using var entries = new NativeList<ServiceUpkeepData>(4, Allocator.Temp);
        long total = 0;

        foreach (var station in _stations.Values)
        {
            var building = station.Building;
            if (!Live(building) || EntityManager.HasComponent<Temp>(building) ||
                !EntityManager.HasComponent<CityServiceUpkeep>(building) ||
                !prefabReferences.TryGetComponent(building, out var reference) ||
                !prefabUpkeep.HasBuffer(reference.m_Prefab) ||
                !EntityManager.HasComponent<ServiceObjectData>(reference.m_Prefab))
                continue;

            var service = EntityManager.GetComponentData<ServiceObjectData>(reference.m_Prefab).m_Service;
            if (!EntityManager.HasComponent<CollectedCityServiceBudgetData>(service) ||
                !EntityManager.HasBuffer<CollectedCityServiceUpkeepData>(service))
                continue;

            bool inactive = EntityManager.HasComponent<Building>(building) &&
                BuildingUtils.CheckOption(EntityManager.GetComponentData<Building>(building), BuildingOption.Inactive);
            entries.Clear();
            CityServiceUpkeepSystem.GetUpkeepWithUsageScale(entries, prefabUpkeep, installedUpgrades,
                prefabReferences, serviceUsage, building, reference.m_Prefab, inactive);
            int wages = CityServiceUpkeepSystem.GetUpkeepOfEmployeeWage(employees, building, economyParameters, inactive);

            foreach (var entry in entries)
            {
                var upkeep = entry.m_Upkeep;
                if (upkeep.m_Amount <= 0) continue;
                if (upkeep.m_Resource != Resource.Money)
                {
                    total += Mathf.RoundToInt(upkeep.m_Amount *
                        EconomyUtils.GetMarketPrice(upkeep.m_Resource, resourcePrefabs, ref resourceData));
                    continue;
                }

                float cost = upkeep.m_Amount * moneyPrice;
                CityUtils.ApplyModifier(ref cost, modifiers, CityModifierType.CityServiceBuildingBaseUpkeepCost);
                cost += wages;
                if (inactive) cost *= 0.1f;
                moneyByService.TryGetValue(service, out long serviceCost);
                moneyByService[service] = serviceCost + Mathf.RoundToInt(cost);
            }
        }

        foreach (var service in moneyByService)
        {
            int budget = 100;
            foreach (var setting in budgets)
            {
                if (setting.m_Service != service.Key) continue;
                budget = setting.m_Budget;
                break;
            }
            total += Mathf.RoundToInt(service.Value * (budget / 100f));
        }

        return total;
    }
}
