using Sandbox;
using System.Collections.Generic;

namespace ShadowsOfTheEmpire;

public sealed partial class HothMission : Component
{
	[Property] public string Source { get; set; }
	internal HothLevel Level;
	internal HothBattle Battle { get; private set; }
	internal bool Briefing => Battle == null || Battle.Briefing > 0;
	readonly List<Snowspeeder> craft = new();
	readonly ProbeDroid[] probes = new ProbeDroid[4];
	readonly HothScout[] scouts = new HothScout[4];
	readonly HothWalker[] walkers = new HothWalker[2];
	readonly HothGun[] guns = new HothGun[3];
	HothGenerator generator;
	readonly HothWing[] wings = new HothWing[4];
	readonly List<IDamageable> candidates = new();
	double scanned = -1;
	int generation;
	internal Snowspeeder Lead
	{
		get
		{
			foreach ( var ship in craft )
				if ( ship.IsValid() && ship.Health > 0 && ship.Cockpit.IsOccupied ) return ship;
			return null;
		}
	}

	internal bool Engaged { get; private set; }
	// 4751C0 re-wakes the list after the camera pass. Only the live
	// briefing generation can run locomotion without combat.
	internal bool Presenting( int waveGeneration ) => Networking.IsHost && !leaving &&
		Battle is { Briefing: > 0 } && generation == waveGeneration && Battle.Generation == waveGeneration;

	internal List<IDamageable> Candidates()
	{
		if ( scanned == Time.NowDouble ) return candidates;
		scanned = Time.NowDouble;
		candidates.Clear();
		foreach ( var receiver in Scene.GetAllComponents<IDamageable>() )
		{
			if ( receiver is Component actor && (actor is Snowspeeder or Sandbox.Npcs.BaseNpc || actor.Tags.Has( "npc" )) )
				if ( actor is not HothGun ) candidates.Add( receiver );
		}
		return candidates;
	}

	internal Component RebelTarget( Component shooter, Vector3 origin, Component current )
	{
		bool wing = shooter is HothWing;
		float range = (wing ? 400 : 1800) * PcMeshes.Scale;
		float best = range * range;
		Component result = null;
		void Consider( Component candidate )
		{
			if ( !ImperialTargets.Hostile( candidate, shooter ) ) return;
			var delta = HothGun.Center( candidate ) - origin;
			if ( wing && delta.Normal.Dot( shooter.WorldRotation.Forward ) < .9659258f ) return;
			float distance = delta.LengthSquared;
			if ( distance >= best ) return;
			result = candidate;
			best = distance;
		}
		// 43F180 retains the previous valid target before comparing by type.
		Consider( current );
		if ( result.IsValid() ) return result;
		if ( !wing ) foreach ( var walker in walkers ) if ( walker.IsValid() ) Consider( walker.HeadZone );
		foreach ( var probe in probes ) Consider( probe );
		foreach ( var scout in scouts ) Consider( scout );
		if ( wing ) foreach ( var walker in walkers ) if ( walker.IsValid() ) Consider( walker.HeadZone );
		return result;
	}

	internal Component ProbeTarget( ProbeDroid probe, Vector3 eye, Component best )
	{
		const float range = 350 * PcMeshes.Scale;
		float limit = best.IsValid() ? eye.DistanceSquared( ImperialTargets.Center( best ) ) : range * range;
		foreach ( var gun in guns )
		{
			if ( !ImperialTargets.Hostile( gun, probe ) ) continue;
			float distance = eye.DistanceSquared( HothGun.Center( gun ) );
			if ( distance >= limit ) continue;
			limit = distance;
			best = gun;
		}
		return best;
	}

	void ClearWave()
	{
		if ( generator.IsValid() ) generator.ClearRoster();
		foreach ( var wing in wings )
			if ( wing.IsValid() ) wing.GameObject.Destroy();
		System.Array.Clear( wings );
		foreach ( var scout in scouts )
			if ( scout.IsValid() ) scout.GameObject.Destroy();
		System.Array.Clear( scouts );
		foreach ( var walker in walkers )
			if ( walker.IsValid() ) walker.GameObject.Destroy();
		System.Array.Clear( walkers );
		foreach ( var probe in probes )
			if ( probe.IsValid() ) probe.GameObject.Destroy();
		System.Array.Clear( probes );
		candidates.Clear();
		scanned = -1;
	}

	void WakeWave()
	{
		if ( ProbeBank.Current() == null || SpeederAssets.Current() == null ) return;
		foreach ( var entry in Battle.Current.Entries )
		{
			if ( entry.Unit == HothUnit.Speeder && entry.Slot > 0 && Battle.Active( entry.Unit, entry.Slot ) )
			{
				if ( wings[entry.Slot].IsValid() ) continue;
				var leader = entry.Escort < 0 ? null : walkers[entry.Escort];
				if ( entry.Escort >= 0 && !leader.IsValid() ) return;
				var wing = HothWing.Spawn( this, entry, leader );
				if ( !wing.IsValid() ) return;
				wings[entry.Slot] = wing;
				generator.Remember( HothUnit.Speeder, entry.Slot, wing );
				continue;
			}
			if ( entry.Unit == HothUnit.Walker && Battle.Active( entry.Unit, entry.Slot ) )
			{
				if ( walkers[entry.Slot].IsValid() ) continue;
				if ( HothNpc.Current()?.Rig == null ) return;
				var target = new GameObject( false, $"ATAT {entry.Slot}" ) { NetworkMode = NetworkMode.Object };
				target.WorldPosition = WorldTransform.PointToWorld( entry.Position * PcMeshes.Scale );
				target.WorldRotation = WorldRotation * Rotation.FromYaw( entry.Angles.x );
				target.AddComponent<WalkerTowTarget>();
				var walker = target.AddComponent<HothWalker>();
				walker.BindWave( this, entry.Slot );
				target.Enabled = true;
				if ( Networking.IsActive && !target.NetworkSpawn( HothMission.SpawnOptions ) ) { target.Destroy(); return; }
				walkers[entry.Slot] = walker;
				generator.Remember( HothUnit.Walker, entry.Slot, walker );
				continue;
			}
			if ( entry.Unit == HothUnit.Scout && Battle.Active( entry.Unit, entry.Slot ) )
			{
				if ( !scouts[entry.Slot].IsValid() )
				{
					var escort = entry.Escort < 0 ? null : walkers[entry.Escort];
					if ( entry.Escort >= 0 && !escort.IsValid() ) return;
					var scout = HothScout.Spawn( this, entry, escort );
					if ( !scout.IsValid() ) return;
					scouts[entry.Slot] = scout;
					generator.Remember( HothUnit.Scout, entry.Slot, scout );
				}
				continue;
			}
			if ( entry.Unit != HothUnit.Probe || probes[entry.Slot].IsValid() ||
				!Battle.Active( entry.Unit, entry.Slot ) ) continue;
			var obj = new GameObject( false, $"PRBT {entry.Slot}" ) { NetworkMode = NetworkMode.Object };
			obj.Tags.Add( "npc" );
			obj.Tags.Add( "imperial" );
			obj.WorldPosition = WorldTransform.PointToWorld( entry.Position * PcMeshes.Scale );
			obj.WorldRotation = WorldRotation * Rotation.FromYaw( entry.Angles.x );
			var probe = obj.AddComponent<ProbeDroid>();
			probe.PrepareHull();
			probe.BindPatrol( this, entry.Slot, entry.Position );
			obj.Enabled = true;
			if ( Networking.IsActive && !obj.NetworkSpawn( HothMission.SpawnOptions ) ) { obj.Destroy(); return; }
			probes[entry.Slot] = probe;
			generator.Remember( HothUnit.Probe, entry.Slot, probe );
		}
		generation = Battle.Generation;
		if ( Briefing )
		{
			Component focus = Battle.Current.Index switch
			{
				0 => probes[0], 1 => scouts[1], 2 => walkers[0], _ => walkers[1]
			};
			generator.Introduce( Battle.Current.Index, focus );
		}
		else generator.Fly();
	}

	internal static Transform StartPose( LevelData.HothWave wave )
	{
		var lead = wave.Entries[0];
		return new Transform( lead.Position * PcMeshes.Scale,
			Rotation.From( new Angles( -lead.Angles.y, lead.Angles.x + 90, lead.Angles.z ) ) );
	}

	protected override void OnStart()
	{
		if ( Scene.IsEditor ) return;
		if ( Level == null && !string.IsNullOrEmpty( Source ) )
			Level = Sandbox.Mounting.Directory.Get( "sote" )?.GetByPath( Source ) as HothLevel;
		if ( Networking.IsHost && Level?.Waves != null ) Battle = new HothBattle( Level.Waves );
	}

	internal static bool Overlap( Transform spawn, BBox hull, Transform other, BBox otherHull )
		=> hull.Overlaps( otherHull.Transform( spawn.ToLocal( other ) ) );

	bool Occupied( Transform spawn, BBox hull, Snowspeeder moving )
	{
		foreach ( var ship in craft )
		{
			if ( !ship.IsValid() || ship == moving || ship.Health <= 0 ) continue;
			var box = ship.GetComponent<BoxCollider>();
			if ( box.IsValid() && Overlap( spawn, hull, ship.WorldTransform, BBox.FromPositionAndSize( box.Center, box.Scale ) ) )
				return true;
		}
		return false;
	}

	internal static Transform Candidate( Transform start, float width, int i )
	{
		int lane = i % 2 == 0 ? -i / 2 : (i + 1) / 2;
		start.Position += start.Rotation * Vector3.Left * (lane * width * 1.1f);
		return start;
	}

	void Place( PlayerController pilot, Snowspeeder moving = null )
	{
		var assets = SpeederAssets.Current();
		if ( assets?.Hull == null ) return;
		var hull = assets.Hull.Bounds;
		var start = WorldTransform.ToWorld( StartPose( Battle.Current ) );
		// Search the lead position first and then alternate sides as in SkyMission.
		for ( int i = 0; i <= 2 * craft.Count; i++ )
		{
			var spawn = Candidate( start, hull.Size.y, i );
			if ( Occupied( spawn, hull, moving ) ) continue;
			var center = spawn.PointToWorld( hull.Center );
			var hit = Scene.Trace.Box( hull.Size, center, center ).Rotated( spawn.Rotation )
				.IgnoreGameObjectHierarchy( moving.IsValid() ? moving.GameObject : pilot.GameObject ).Run();
			if ( hit.Hit || hit.StartedSolid ) continue;
			if ( moving.IsValid() )
			{
				moving.BeginWave( spawn, Battle.Current.Index );
				return;
			}
			var obj = new GameObject( false, "Snowspeeder" ) { WorldTransform = spawn, NetworkMode = NetworkMode.Object };
			obj.Tags.Add( "vehicle" );
			var ship = obj.AddComponent<Snowspeeder>();
			ship.Mission = this;
			ship.Director = generator;
			ship.Assigned = pilot;
			ship.BeginWave( spawn, Battle.Current.Index );
			ship.PrepareSeat( assets );
			obj.Enabled = true;
			if ( Networking.IsActive && !obj.NetworkSpawn( HothMission.SpawnOptions ) ) { obj.Destroy(); return; }
			craft.Add( ship );
			ship.Cockpit.Sit( pilot );
			return;
		}
	}

	static void Release( Snowspeeder ship )
	{
		if ( !ship.IsValid() ) return;
		if ( ship.Cockpit.IsValid() && ship.Cockpit.GetOccupant() is {} player && player.IsValid() )
			ship.Cockpit.Eject( player );
		ship.Assigned = null;
		ship.GameObject.Destroy();
	}

	protected override void OnUpdate()
	{
		if ( Battle == null || !Networking.IsHost || Level?.Waves == null || leaving ) return;
		AdvanceBattle();
		if ( Networking.IsActive && generator.IsValid() && Battle != null )
			generator.SaveBattle( Battle, generation );
	}

	void AdvanceBattle()
	{
		if ( Battle.Complete )
		{
			if ( Battle.AdvanceFade( Time.Delta ) ) generator.ShowResults( Battle );
			return;
		}
		if ( !generator.IsValid() )
		{
			generator = HothGenerator.Spawn( this );
			if ( !generator.IsValid() ) return;
		}
		for ( int i = 0; i < guns.Length; i++ )
			if ( !guns[i].IsValid() && SpeederAssets.Current() != null )
			{
				guns[i] = HothGun.Spawn( this, i );
				if ( guns[i].IsValid() ) generator.RememberGun( i, guns[i] );
			}
		bool occupied = false, waiting = false;
		for ( int i = craft.Count - 1; i >= 0; i-- )
		{
			var ship = craft[i];
			if ( !ship.IsValid() || !SewerScripts.Living( ship.Assigned ) || ship.Assigned.Network.Owner is { IsActive: false } )
			{
				Release( ship );
				craft.RemoveAt( i );
				continue;
			}
			if ( ship.Health <= 0 ) continue;
			if ( ship.Wave != Battle.Current.Index )
			{
				Place( ship.Assigned, ship );
				if ( ship.Wave != Battle.Current.Index ) waiting = true;
			}
			if ( ship.Cockpit.GetOccupant() == ship.Assigned ) occupied = true;
		}
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( !SewerScripts.Living( player ) || player.Network.Owner is { IsActive: false } ||
				player.GetComponentInParent<BaseChair>().IsValid() ) continue;
			Snowspeeder assigned = null;
			foreach ( var ship in craft )
				if ( ship.Assigned == player ) { assigned = ship; break; }
			if ( assigned == null ) Place( player );
			else if ( assigned.Health > 0 && !assigned.Cockpit.IsOccupied ) assigned.Cockpit.Sit( player );
		}
		if ( generation != Battle.Generation )
		{
			if ( generation != 0 ) { ClearWave(); generation = 0; }
			WakeWave();
		}
		Engaged = occupied && generation == Battle.Generation && !Briefing;
		if ( !Engaged ) { candidates.Clear(); scanned = -1; }
		if ( (!occupied && !Battle.InOutro) || waiting || generation != Battle.Generation ) return;
		if ( Briefing )
		{
			if ( Battle.AdvanceBriefing( Time.Delta ) )
			{
				ClearWave();
				generation = 0;
			}
			return;
		}
		if ( Battle.CheckClear( Time.Delta, 0, false, false ) == HothBattle.Change.BeginOutro )
		{
			generator.StageClear( Battle.Current.Index );
			if ( Battle.Current.Index == 3 ) generator.Exit();
		}
		generator.Advance( Time.Delta );
		switch ( Battle.Present( Time.Delta, false, false ) )
		{
			case HothBattle.Change.GeneratorView: generator.Cut(); break;
			case HothBattle.Change.NextWave: Engaged = false; break;
			case HothBattle.Change.Complete:
				Engaged = false;
				generator.FadeOut();
				break;
		}
	}

	bool leaving;
	internal bool ResultsReady => !leaving && Battle?.Results == true;
	internal void LeaveBattle()
	{
		leaving = true;
		foreach ( var ship in craft ) Release( ship );
		craft.Clear();
	}

	internal bool GeneratorExit => generator.IsValid() && generator.Exiting;

	protected override void OnDestroy()
	{
		Engaged = false;
		ClearWave();
		if ( generator.IsValid() ) generator.GameObject.Destroy();
		generator = null;
		foreach ( var gun in guns ) if ( gun.IsValid() ) gun.GameObject.Destroy();
		System.Array.Clear( guns );
		foreach ( var ship in craft ) Release( ship );
		craft.Clear();
		Battle = null;
		Level = null;
	}
}
