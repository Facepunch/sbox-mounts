using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

// The generator outlives wave changes. Keep only native network values and
// component IDs here, never a peer's local level, rig or mission component.
public sealed partial class HothGenerator : Component.INetworkListener
{
	[Sync( SyncFlags.FromHost )] internal Guid MapId { get; set; }
	[Sync( SyncFlags.FromHost )] NetDictionary<int, Guid> Roster { get; set; } = new();
	[Sync( SyncFlags.FromHost )] NetDictionary<int, Guid> Guns { get; set; } = new();
	[Sync( SyncFlags.FromHost )] int Index { get; set; }
	[Sync( SyncFlags.FromHost )] int Generation { get; set; }
	[Sync( SyncFlags.FromHost )] int Prepared { get; set; }
	[Sync( SyncFlags.FromHost )] int Enemies { get; set; }
	[Sync( SyncFlags.FromHost )] int Wings { get; set; }
	[Sync( SyncFlags.FromHost )] int Tripped { get; set; }
	[Sync( SyncFlags.FromHost )] int SpeederCount { get; set; }
	[Sync( SyncFlags.FromHost )] double Elapsed { get; set; }
	[Sync( SyncFlags.FromHost )] float Briefing { get; set; }
	[Sync( SyncFlags.FromHost )] float Cleared { get; set; }
	[Sync( SyncFlags.FromHost )] float Outro { get; set; }
	[Sync( SyncFlags.FromHost )] bool Complete { get; set; }
	[Sync( SyncFlags.FromHost )] float Fade { get; set; }

	// The four authored FourCCs stay distinct when reserving two slot bits.
	static int Key( HothUnit unit, int slot ) => ((int)unit << 2) | slot;
	internal void Remember( HothUnit unit, int slot, Component actor )
	{
		if ( Networking.IsActive ) Roster[Key( unit, slot )] = actor.Id;
	}
	internal void RememberGun( int slot, HothGun gun )
	{
		if ( Networking.IsActive ) Guns[slot] = gun.Id;
	}
	internal void ClearRoster() => Roster.Clear();
	internal HothGun Gun( int slot ) => Guns.TryGetValue( slot, out var id )
		? Scene.Directory.FindComponentByGuid( id ) as HothGun : null;
	internal Component Actor( HothWake entry ) => Roster.TryGetValue( Key( entry.Unit, entry.Slot ), out var id )
		? Scene.Directory.FindComponentByGuid( id ) : null;

	internal void SaveBattle( HothBattle battle, int prepared )
	{
		var s = battle.Capture();
		if ( Generation != s.Generation ) Generation = s.Generation;
		if ( Prepared != prepared ) Prepared = prepared;
		if ( Index != s.Index ) Index = s.Index;
		if ( Enemies != s.Enemies ) Enemies = s.Enemies;
		if ( Wings != s.Wings ) Wings = s.Wings;
		if ( Tripped != s.Tripped ) Tripped = s.Tripped;
		if ( SpeederCount != s.Count ) SpeederCount = s.Count;
		if ( Points != s.Points ) Points = s.Points;
		if ( Reserves != s.Reserves ) Reserves = s.Reserves;
		if ( Elapsed != s.Elapsed ) Elapsed = s.Elapsed;
		if ( Briefing != s.Briefing ) Briefing = s.Briefing;
		if ( Cleared != s.Cleared ) Cleared = s.Cleared;
		if ( Outro != s.Outro ) Outro = s.Outro;
		if ( Complete != s.Complete ) Complete = s.Complete;
		if ( Fade != s.Fade ) Fade = s.Fade;
	}

	bool recovering;
	void Component.INetworkListener.OnBecameHost( Connection previousHost )
	{
		recovering = !owner.IsValid();
		Recover();
	}

	void Recover()
	{
		if ( !recovering || !Networking.IsActive || !Networking.IsHost ) return;
		if ( Scene.Directory.FindComponentByGuid( MapId ) is not MapInstance map || map.MapName != HothLevel.Campaign ) return;
		var mission = map.GetComponentInChildren<HothMission>();
		if ( !mission.IsValid() || mission.Level?.Waves == null || Generation == 0 ) return;
		if ( SpeederAssets.Current()?.Hull == null || ProbeBank.Current() == null ) return;
		recovering = false;
		owner = mission;
		mission.Resume( this, new HothBattle.Snapshot( Index, Generation, Enemies, Wings, Tripped, SpeederCount,
			Points, Reserves, Elapsed, Briefing, Cleared, Outro, Complete, Fade ), Prepared );
	}
}

public sealed partial class HothMission
{
	internal static NetworkSpawnOptions SpawnOptions => new() { StartEnabled = true,
		OrphanedMode = NetworkOrphaned.Host, OwnerTransfer = OwnerTransfer.Fixed };

	internal void Resume( HothGenerator director, HothBattle.Snapshot snapshot, int prepared )
	{
		if ( leaving || Battle != null || !Networking.IsHost || !Networking.IsActive ) return;
		generator = director;
		Battle = new HothBattle( Level.Waves, snapshot );
		generation = prepared;
		for ( int i = 0; i < guns.Length; i++ )
		{
			guns[i] = director.Gun( i );
			if ( guns[i].IsValid() ) guns[i].Resume( this );
		}

		// WakeWave can be partway through its ordered list. Reattach existing
		// slots first so it can finish without spawning a second copy.
		// NextWave can publish the next battle before the previous roster retires.
		var rosterWave = prepared > 0 && prepared != snapshot.Generation && snapshot.Index > 0
			? Level.Waves[snapshot.Index-1] : Battle.Current;
		foreach ( var entry in rosterWave.Entries )
		{
			int slot = entry.Slot;
			var leader = entry.Escort < 0 ? null : walkers[entry.Escort];
			switch ( director.Actor( entry ) )
			{
				case HothWalker walker:
					walkers[slot] = walker;
					walker.Resume( this, slot );
					break;
				case HothWing wing:
					wings[slot] = wing;
					wing.Resume( this, entry, leader );
					break;
				case HothScout scout:
					scouts[slot] = scout;
					scout.Resume( this, leader );
					break;
				case ProbeDroid probe:
					probes[slot] = probe;
					probe.Resume( this, entry );
					break;
			}
		}
		foreach ( var ship in Scene.GetAllComponents<Snowspeeder>() )
		{
			if ( ship.Director != director ) continue;
			ship.Resume( this );
			craft.Add( ship );
		}
	}
}
