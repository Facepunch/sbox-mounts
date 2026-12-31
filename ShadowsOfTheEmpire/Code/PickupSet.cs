using Sandbox;
using System.Collections.Generic;

namespace ShadowsOfTheEmpire;

public sealed class PickupFloor : Component
{
	[Property] public int Region { get; set; }
}

// One scan per authored world. A standalone prefab owns just its own display.
public sealed class PickupSet : Component, Component.INetworkListener
{
	[Property] public float TrainRadius { get; set; }
	[Property] public float TrainHeight { get; set; }
	[Property] public int Level { get; set; }
	PickupSpin[] items;
	Dictionary<int, List<PickupSpin>> groups;
	FootScene source;
	TrainRun train;
	PickupRun run;
	MapInstance map;
	ulong applied;
	bool consumed;
	float retry;
	// IsHost also becomes true when a guest disconnects, while the old
	// local map can still tick. Only startup or an actual host migration
	// may acquire the authority to bind runs, equip players and take items.
	bool authority;
	SewerScripts scripts;
	SewerWater water;

	protected override void OnStart()
	{
		if ( Scene.IsEditor ) return;
		items = System.Linq.Enumerable.ToArray( GameObject.GetComponentsInChildren<PickupSpin>( true ) );
		authority = Networking.IsHost;
		if ( Level == 0 ) return;
		map = GetComponentInParent<MapInstance>();
		if ( authority ) IndexItems();
	}

	void INetworkListener.OnBecameHost( Connection previous )
	{
		if ( Scene.IsEditor || items == null || authority ) return;
		authority = true;
		if ( Level == 0 ) return;
		run = null; // rebind the transferred snapshot to this local world
		IndexItems();
	}

	void IndexItems()
	{
		train = GetComponent<TrainRun>();
		scripts = GetComponent<SewerScripts>();
		water = GetComponent<SewerWater>();
		groups = new();
		foreach ( var item in items )
		{
			if ( !item.IsValid() || item.Kind == 0 ) continue;
			if ( !groups.TryGetValue( item.OwnerRegion, out var list ) ) groups.Add( item.OwnerRegion, list = new() );
			list.Add( item );
		}
		foreach ( var list in groups.Values ) list.Sort( (a,b) => a.Order.CompareTo( b.Order ) );
	}

	void Bind()
	{
		foreach ( var candidate in Scene.GetAllComponents<PickupRun>() )
			if ( candidate.Map == map && candidate.Level == Level &&
				(!Networking.IsHost || !candidate.World.IsValid() || candidate.World == this) )
			{
				run = candidate;
				if ( Networking.IsHost ) run.World = this;
				return;
			}
		if ( !Networking.IsHost ) return;
		var obj = new GameObject( false, "SOTE map pickups" );
		run = obj.AddComponent<PickupRun>();
		run.Map = map;
		run.Level = Level;
		run.World = this;
		obj.Enabled = true;
		if ( Networking.IsActive && !obj.NetworkSpawn() )
		{
			run.World = null;
			run = null;
			obj.Destroy();
			retry = Time.Now + 1;
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( Scene.IsEditor || items == null || consumed ) return;
		if ( Networking.IsHost && !authority ) return;
		if ( Level != 0 )
		{
			if ( !run.IsValid() && Time.Now >= retry ) Bind();
			if ( !run.IsValid() || run.Level != Level ) return;
			if ( run.Taken != applied )
			{
				applied = run.Taken;
				foreach ( var item in items )
					if ( item.IsValid() && item.Kind != 0 && (applied & 1UL << item.Slot) != 0 ) item.Hide();
			}
		}
		if ( !Networking.IsHost ) return;
		if ( Level != 0 && Level != 8 && source?.PickupLinks == null )
		{
			source = Sandbox.Mounting.Directory.Get( "sote" )?.GetByPath( GetComponent<EchoView>().SourcePath ) as FootScene;
			if ( source?.PickupLinks == null ) return;
		}
		foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
		{
			if ( !pc.Active || pc.GetComponentInParent<IDamageable>() is not { Health: > 0 } health ) continue;
			if ( Level == 0 )
			{
				if ( items.Length == 1 && TryTake( items[0], pc, health ) ) return;
				continue;
			}
			int region = -1;
			int[][] links = source?.PickupLinks;
			if ( Level == 8 )
			{
				if ( !train.IsValid() || !train.PickupSector( pc, out region, out var neighbors ) ) continue;
				foreach ( int owner in neighbors ) Scan( owner, pc, health );
			}
			else
			{
				if ( water.IsValid() && !water.TryView( pc, out region, out _ ) ) continue;
				if ( !water.IsValid() && scripts.IsValid() ) region = scripts.RegionOf( pc, -1 );
				if ( region < 0 && pc.GroundObject.IsValid() ) region = Floor( pc.GroundObject );
				if ( region < 0 )
				{
					// 449132 probes from feet + 4.5 PC units. Scenery is not a tag-1 floor.
					var below = Scene.Trace.Ray( pc.WorldPosition + Vector3.Up * (4.5f * PcMeshes.Scale),
						pc.WorldPosition + Vector3.Down * 65536 ).WithTag( "sote_pickup_floor" ).Run();
					if ( below.Hit && below.GameObject.IsValid() ) region = Floor( below.GameObject );
				}
				if ( (uint)region >= links.Length )
				{
					// Approved airborne exception. Reach and sight still apply in TryTake.
					if ( !pc.GroundObject.IsValid() )
						foreach ( var item in items ) TryTake( item, pc, health );
					continue;
				}
				foreach ( int owner in links[region] ) Scan( owner, pc, health );
			}
			Scan( region, pc, health );
		}
	}

	static int Floor( GameObject obj ) => obj.GetComponent<EchoFloor>()?.Region ?? obj.GetComponent<PickupFloor>()?.Region ?? -1;

	void Scan( int owner, PlayerController pc, IDamageable health )
	{
		if ( groups.TryGetValue( owner, out var list ) )
			foreach ( var item in list ) TryTake( item, pc, health );
	}

	bool TryTake( PickupSpin item, PlayerController pc, IDamageable health )
	{
		if ( consumed || !item.IsValid() || item.Kind == 0 || (Level != 0 && (run.Taken & 1UL << item.Slot) != 0) ) return false;
		var delta = item.WorldPosition - pc.WorldPosition;
		if ( Level == 8 )
		{
			// 42496A -> 4087F0 -> 424FF0. HumT has no Humn sight trace.
			float reach = 1.6f * TrainRadius;
			if ( delta.x * delta.x + delta.y * delta.y >= reach * reach ||
				delta.z < -TrainRadius / 3 || delta.z > TrainHeight ) return false;
		}
		else
		{
			if ( !JetPickup.WithinReach( delta ) ) return false;
			var trace = Scene.Trace.Ray( item.WorldPosition, pc.EyePosition )
				.IgnoreGameObjectHierarchy( item.GameObject ).IgnoreGameObjectHierarchy( pc.GameObject )
				.WithoutTags( "npc", "player", "trigger" ).Run();
			if ( trace.StartedSolid || trace.Hit ) return false;
		}
		if ( !PickupGrant.Accept( item, pc, health ) ) return false;
		if ( Level == 0 ) consumed = true;
		else
		{
			run.Taken |= 1UL << item.Slot;
			if ( item.Kind == 21 ) run.ChallengePoints++;
			if ( item.Kind is 8 or 11 ) run.Objectives |= 1 << (item.Kind + 14);
		}
		item.Hide();
		if ( scripts.IsValid() && item.Kind is 8 or 11 ) scripts.Mort( item.Index );
		PickupFeedback.Send( pc, item.Kind, item.Amount, Level == 8 );
		if ( Level == 0 ) GameObject.Destroy();
		return true;
	}

	protected override void OnDestroy()
	{
		if ( authority && Networking.IsHost && run.IsValid() && run.World == this ) run.GameObject.Destroy();
		items = null;
		groups = null;
		source = null;
		water = null;
		scripts = null;
		run = null;
	}
}
