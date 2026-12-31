using Sandbox;
using System;
using System.Collections.Generic;

namespace ShadowsOfTheEmpire;

// One immutable sample per settled map troop. No actor, physics or bank references.
internal readonly record struct SettledTroop( Guid Actor, Transform Placement, float Frame, bool Beast, int CityRig );

// The collision and renderer live on the same local control. Transport the
// authored scalar and use the same pivot math without running actions twice.
public sealed class CampaignMotion : Component
{
	internal bool Presents( EchoEncounter encounter ) => receiver == encounter;
	[Sync( SyncFlags.FromHost )] Guid MapId { get; set; }
	[Sync( SyncFlags.FromHost )] int Segment { get; set; }
	[Sync( SyncFlags.FromHost )] NetDictionary<int, float> Offsets { get; set; } = new();
	// The mount serializer accepts engine values but rejects custom records.
	// All entries are immutable and keyed by the same authored troop slot.
	[Sync( SyncFlags.FromHost )] NetDictionary<int, Transform> Placements { get; set; } = new();
	[Sync( SyncFlags.FromHost )] NetDictionary<int, float> Frames { get; set; } = new();
	[Sync( SyncFlags.FromHost )] NetDictionary<int, int> Rigs { get; set; } = new();
	[Sync( SyncFlags.FromHost )] NetDictionary<int, Guid> Retired { get; set; } = new();
	// City Dfob slots are unique within the current map. Native meshes,
	// parts and collision stay local. Only the host advances their state.
	[Sync( SyncFlags.FromHost )] NetDictionary<int, Transform> Roots { get; set; } = new();
	[Sync( SyncFlags.FromHost )] NetDictionary<int, Vector4> Samples { get; set; } = new();
	[Sync( SyncFlags.FromHost )] internal bool JetFault { get; set; }
	Dictionary<int, GameObject> visuals;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void FaultCue()
	{
		if ( !Networking.IsHost && Segment == 27 && receiver.IsValid() )
			receiver.GetComponentInParent<SewerScripts>()?.AnnounceFault();
	}

	// DATA25 encounters and water are local to each map. Deliver only
	// one-shot presentation via the replicated owner of this run.
	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void SewerBurst( Vector3 point )
	{
		if ( Networking.IsHost || Segment != 25 || !receiver.IsValid() || receiver.Motion != this ) return;
		receiver.CreatureBurst( point );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void WaterCue( Guid playerId, int sample )
	{
		if ( Networking.IsHost || Segment != 25 || !receiver.IsValid() || receiver.Motion != this ) return;
		if ( Scene.Directory.FindComponentByGuid( playerId ) is not PlayerController pc || !pc.IsValid() || pc.IsProxy ) return;
		var water = receiver.GetComponentInParent<SewerWater>();
		if ( water.IsValid() ) water.PlayFeedback( pc, sample );
	}

	internal void Record( int slot, Vector4 sample, Transform? root = null )
	{
		if ( root is {} pose && (!Roots.TryGetValue( slot, out var old ) || old != pose) )
			Roots[slot] = pose;
		if ( !Samples.TryGetValue( slot, out var previous ) || previous != sample )
			Samples[slot] = sample;
	}

	internal bool Read( int slot, out Vector4 sample, GameObject actor = null )
	{
		if ( !Samples.TryGetValue( slot, out sample ) ) return false;
		if ( actor.IsValid() )
		{
			if ( !Roots.TryGetValue( slot, out var pose ) ) return false;
			if ( actor.LocalTransform != pose ) actor.LocalTransform = pose;
		}
		return true;
	}

	bool bodiesChanged = true;
	EchoEncounter receiver;
	bool changed = true;

	internal static CampaignMotion Create( EchoEncounter encounter ) => Create( encounter, encounter.Level );

	internal static CampaignMotion Create( Component source, int segment )
	{
		var map = source.GetComponentInParent<MapInstance>();
		if ( !map.IsValid() ) return null;
		var root = new GameObject( false, "Campaign presentation" ) { NetworkMode = NetworkMode.Object };
		var state = root.AddComponent<CampaignMotion>();
		state.MapId = map.Id;
		state.Segment = segment;
		if ( root.NetworkSpawn( new NetworkSpawnOptions { StartEnabled = true, AlwaysTransmit = true, OwnerTransfer = OwnerTransfer.Fixed } ) )
			return state;
		root.Destroy();
		Log.Warning( "Could not publish campaign control positions" );
		return null;
	}

	internal void Publish( EchoControl control )
	{
		if ( control.Distance == control.Source.Distance )
		{
			if ( Offsets.ContainsKey( control.Index ) ) Offsets.Remove( control.Index );
		}
		else Offsets[control.Index] = control.Distance;
	}

	// City control indices are nonnegative. Hidden regions use their
	// complementary keys so both domains fit the same bounded map stream.
	internal void CityValue( int key, float value )
	{
		if ( !Offsets.TryGetValue( key, out var old ) || old != value ) Offsets[key] = value;
	}

	// City rig indices are nonnegative. Ordinary troops default to -1.
	const int BeastRig = -2;

	internal void Settle( int index, SettledTroop pose )
	{
		if ( !Networking.IsHost || Retired.ContainsKey( index ) ) return;
		Placements[index] = pose.Placement;
		Frames[index] = pose.Frame;
		Rigs[index] = pose.Beast ? BeastRig : pose.CityRig;
		Retired[index] = pose.Actor;
	}

	protected override void OnStart()
	{
		if ( Networking.IsHost ) return;
		Offsets.OnChanged += Changed;
		Retired.OnChanged += BodyChanged;
	}

	void BodyChanged( NetDictionaryChangeEvent<int, Guid> change ) => bodiesChanged = true;

	void RestoreBodies()
	{
		bodiesChanged = false;
		foreach ( var entry in Retired )
		{
			if ( visuals?.ContainsKey( entry.Key ) == true ) continue;
			// Removal and state replication are separate messages. Do not render
			// two sets of joints while the dying proxy is still present.
			if ( Scene.Directory.FindComponentByGuid( entry.Value ).IsValid() ||
				!Placements.TryGetValue( entry.Key, out var placement ) ||
				!Frames.TryGetValue( entry.Key, out var frame ) ||
				!Rigs.TryGetValue( entry.Key, out var rig ) )
			{
				bodiesChanged = true;
				continue;
			}
			var body = EchoCombat.RestoreBody( receiver, entry.Key, new SettledTroop( entry.Value, placement, frame, rig == BeastRig, rig ) );
			if ( !body.IsValid() )
			{
				bodiesChanged = true;
				continue;
			}
			visuals ??= new();
			visuals.Add( entry.Key, body );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void FreighterCue( int sample, Vector3 point )
	{
		if ( Networking.IsHost || !freighter.IsValid() || freighter.Level != Segment ) return;
		freighter.Play( sample, point );
	}

	SuprosaMission freighter;

	void Changed( NetDictionaryChangeEvent<int, float> change ) => changed = true;

	protected override void OnUpdate()
	{
		if ( Networking.IsHost || Segment == 0 ) return;
		if ( Segment is 20 or 21 or 22 )
		{
			if ( !freighter.IsValid() )
			{
				if ( Scene.Directory.FindComponentByGuid( MapId ) is not MapInstance instance ) return;
				freighter = instance.GameObject.GetComponentInChildren<SuprosaMission>();
				receiver = instance.GameObject.GetComponentInChildren<EchoEncounter>();
				if ( receiver.IsValid() && receiver.Level == Segment ) receiver.Motion = this;
				changed = true;
			}
			if ( bodiesChanged && receiver.IsValid() && receiver.Motion == this ) RestoreBodies();
			if ( changed && freighter.IsValid() && freighter.Level == Segment && freighter.Restore( Offsets ) )
				changed = false;
			return;
		}
		if ( !changed && !bodiesChanged && receiver.IsValid() ) return;
		if ( !receiver.IsValid() )
		{
			if ( receiver is not null ) ReleaseWorld();
			if ( Scene.Directory.FindComponentByGuid( MapId ) is not MapInstance map ) return;
			foreach ( var candidate in map.GameObject.GetComponentsInChildren<EchoEncounter>() )
			{
				if ( candidate.Level != Segment ) continue;
				receiver = candidate;
				if ( Segment is 25 or 26 or 27 ) receiver.Motion = this;
				break;
			}
		}
		if ( !receiver.IsValid() ) return;
		if ( bodiesChanged ) RestoreBodies();
		if ( changed && Segment is 25 or 26 or 27 )
		{
			var city = receiver.GetComponentInParent<SewerScripts>();
			if ( city.IsValid() && city.Restore( Offsets ) ) changed = false;
			return;
		}
		if ( !changed || receiver.Controls is not {} controls ) return;
		changed = false;
		foreach ( var control in controls )
		{
			if ( !control.IsValid() || control.Source == null ) continue;
			control.RestoreDistance( Offsets.TryGetValue( control.Index, out var at ) ? at : control.Source.Distance );
		}
	}

	protected override void OnDestroy()
	{
		freighter = null;
		Offsets.OnChanged -= Changed;
		Retired.OnChanged -= BodyChanged;
		ReleaseWorld();
	}

	void ReleaseWorld()
	{
		changed = bodiesChanged = true;
		if ( visuals != null )
			foreach ( var body in visuals.Values )
				if ( body.IsValid() ) body.Destroy();
		visuals = null;
		if ( receiver.IsValid() && receiver.Motion == this ) receiver.Motion = null;
		receiver = null;
	}
}
