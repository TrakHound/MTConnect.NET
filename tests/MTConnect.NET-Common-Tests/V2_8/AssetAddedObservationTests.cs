// Copyright (c) 2026 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using System.Linq;
using MTConnect.Agents;
using MTConnect.Assets.Files;
using MTConnect.Configurations;
using MTConnect.Devices;
using MTConnect.Devices.DataItems;
using MTConnect.Observations;
using NUnit.Framework;

namespace MTConnect.Tests.Common.V2_8
{
    // Pins how the Agent reports Assets on the Device's AssetAdded / AssetChanged /
    // AssetRemoved DataItems.
    //
    //   - XMI v2.6: AssetAdded introduced; AssetChanged narrowed to an Asset that
    //     changed (not one that was added).
    //   - XMI v2.8: Device.observesAssetAdded makes AssetAdded one of the
    //     DataItems every Device observes.
    //   - Reference implementation: cppagent (src/mtconnect/agent.cpp
    //     Agent::receiveAsset / notifyAssetRemoved) adds AssetAdded from schema
    //     2.6, reports a new Asset on AssetAdded and an existing one on
    //     AssetChanged, and makes AssetAdded / AssetChanged UNAVAILABLE when the
    //     Asset they show changes or is removed.
    /// <summary>Pins the AssetAdded / AssetChanged reporting of new, changed and removed Assets.</summary>
    [TestFixture]
    public class AssetAddedObservationTests
    {
        private static MTConnectAgentBroker CreateBroker(System.Version? version = null)
        {
            var configuration = new AgentConfiguration { DefaultVersion = version ?? MTConnectVersions.Version28 };
            var broker = new MTConnectAgentBroker(configuration, initializeAgentDevice: false);
            broker.AddDevice(new Device { Id = "d1", Name = "d1", Uuid = "d1" });
            return broker;
        }

        private static FileAsset NewFileAsset(string assetId)
        {
            return new FileAsset { AssetId = assetId, Size = 1, VersionId = "1" };
        }

        private static string? Current(MTConnectAgentBroker broker, string type)
        {
            var dataItem = broker.GetDevice("d1")!.DataItems.Single(o => o.Type == type);
            var observation = broker.GetCurrentObservations("d1", dataItem.Id).SingleOrDefault();
            return observation?.GetValue(ValueKeys.Result);
        }

        /// <summary>A new Asset is reported on AssetAdded and leaves AssetChanged alone.</summary>
        [Test]
        public void New_asset_is_reported_on_AssetAdded()
        {
            using var broker = CreateBroker();

            broker.AddAsset("d1", NewFileAsset("a1"));

            Assert.That(Current(broker, AssetAddedDataItem.TypeId), Is.EqualTo("a1"));
            Assert.That(Current(broker, AssetChangedDataItem.TypeId), Is.EqualTo(Observation.Unavailable));
        }

        /// <summary>Updating an Asset reports it on AssetChanged and clears AssetAdded, which showed it.</summary>
        [Test]
        public void Updated_asset_is_reported_on_AssetChanged_and_clears_AssetAdded()
        {
            using var broker = CreateBroker();

            broker.AddAsset("d1", NewFileAsset("a1"));
            broker.AddAsset("d1", NewFileAsset("a1"));

            Assert.That(Current(broker, AssetChangedDataItem.TypeId), Is.EqualTo("a1"));
            Assert.That(Current(broker, AssetAddedDataItem.TypeId), Is.EqualTo(Observation.Unavailable));
        }

        /// <summary>Updating a different Asset than the one AssetAdded shows leaves AssetAdded as it is.</summary>
        [Test]
        public void Updating_another_asset_keeps_AssetAdded()
        {
            using var broker = CreateBroker();

            broker.AddAsset("d1", NewFileAsset("a1"));
            broker.AddAsset("d1", NewFileAsset("a2"));
            broker.AddAsset("d1", NewFileAsset("a1"));

            Assert.That(Current(broker, AssetAddedDataItem.TypeId), Is.EqualTo("a2"));
            Assert.That(Current(broker, AssetChangedDataItem.TypeId), Is.EqualTo("a1"));
        }

        /// <summary>Removing the Asset that AssetAdded / AssetChanged show makes them UNAVAILABLE.</summary>
        [Test]
        public void Removing_an_asset_clears_AssetAdded_and_AssetChanged_that_show_it()
        {
            using var broker = CreateBroker();

            broker.AddAsset("d1", NewFileAsset("a1"));
            broker.RemoveAsset("a1");

            Assert.That(Current(broker, AssetRemovedDataItem.TypeId), Is.EqualTo("a1"));
            Assert.That(Current(broker, AssetAddedDataItem.TypeId), Is.EqualTo(Observation.Unavailable));

            broker.AddAsset("d1", NewFileAsset("a2"));
            broker.AddAsset("d1", NewFileAsset("a2"));
            broker.RemoveAsset("a2");

            Assert.That(Current(broker, AssetChangedDataItem.TypeId), Is.EqualTo(Observation.Unavailable));
        }

        /// <summary>The AssetAdded / AssetChanged DataItems the Agent adds are discrete, as cppagent declares them.</summary>
        [Test]
        public void Added_AssetAdded_and_AssetChanged_are_discrete()
        {
            using var broker = CreateBroker();
            var dataItems = broker.GetDevice("d1")!.DataItems;

            Assert.That(dataItems.Single(o => o.Type == AssetAddedDataItem.TypeId).Discrete, Is.True);
            Assert.That(dataItems.Single(o => o.Type == AssetChangedDataItem.TypeId).Discrete, Is.True);
        }

        /// <summary>The Agent device carries a discrete AssetAdded from v2.6, like cppagent's, and none before.</summary>
        [Test]
        public void Agent_device_has_a_discrete_AssetAdded_from_v2_6()
        {
            using var v28 = new MTConnectAgentBroker(new AgentConfiguration { DefaultVersion = MTConnectVersions.Version28 });
            var agentDataItems = v28.Agent.DataItems;
            Assert.That(agentDataItems.Single(o => o.Type == AssetAddedDataItem.TypeId).Discrete, Is.True);
            Assert.That(agentDataItems.Single(o => o.Type == AssetChangedDataItem.TypeId).Discrete, Is.True);

            using var v25 = new MTConnectAgentBroker(new AgentConfiguration { DefaultVersion = MTConnectVersions.Version25 });
            Assert.That(v25.Agent.DataItems.Any(o => o.Type == AssetAddedDataItem.TypeId), Is.False);
        }

        /// <summary>Before v2.6 there is no AssetAdded, so a new Asset is reported on AssetChanged as before.</summary>
        [Test]
        public void Before_v2_6_new_asset_is_reported_on_AssetChanged()
        {
            using var broker = CreateBroker(MTConnectVersions.Version25);

            broker.AddAsset("d1", NewFileAsset("a1"));

            Assert.That(broker.GetDevice("d1")!.DataItems.Any(o => o.Type == AssetAddedDataItem.TypeId), Is.False);
            Assert.That(Current(broker, AssetChangedDataItem.TypeId), Is.EqualTo("a1"));
        }
    }
}
