using Sandbox;
using System.Linq;

namespace ShadowsOfTheEmpire;

// MapInstance unloads the old map before resolving a new URI. Check the
// mounted scene first, while the current encounter and pawn are still intact.
public sealed class CampaignTransfer : Component
{
	internal const string EchoStart = "mount://sote/maps/echo_campaign.scene";
	internal const string GallStart = "mount://sote/maps/gall_campaign.scene";
	internal const string TrainStart = "mount://sote/maps/ord_mantell_train.scene";

	MapInstance map;
	string destination, spawnName;
	float elapsed;
	internal const float LoadTimeout = 120;

	internal static bool TryBegin( Component source, string origin, PlayerController player )
	{
		return player.IsValid() && Begin( source, origin );
	}

	// City scripts have already accepted LEnd or consumed TelP. Neither
	// event requires a second player lookup after the exit delay.
	internal static bool FinishCity( SewerScripts source ) =>
		source.Level is 25 or 26 && Begin( source, source.Level == 25 ? FootLevel.SewerMap : FootLevel.PalaceA );

	// 433D52 -> 411660 -> 44F570 maps the successful DATA17
	// continuation past 18 and 19 to DATA20. Standalone seats never call this.
	internal static bool FinishRace( RaceMission race ) =>
		race.IsValid() && race.Finished && Begin( race, RaceLevel.RacePath );

	// DATA22 requires LEnd, independently of Mort. The campaign route allows
	// skipping the DATA24 interlude selected by 44F5A6.
	internal static bool FinishFreighter( SuprosaMission mission ) => mission.IsValid() && mission.Level switch
	{
		20 => Begin( mission, FootLevel.FreighterA ),
		21 => Begin( mission, FootLevel.FreighterB ),
		22 when mission.LevelComplete => Begin( mission, FootLevel.FreighterC ),
		_ => false
	};

	internal static bool FinishHoth( HothMission mission ) =>
		mission.IsValid() && mission.ResultsReady && Begin( mission, HothLevel.Campaign );

	internal static bool FinishChase( SkyMission mission ) =>
		mission.IsValid() && mission.Active && mission.Level == 29 && Begin( mission, SkyLevel.Chase );

	static bool Begin( Component source, string origin )
	{
		if ( !Networking.IsHost || !source.IsValid() ) return false;
		var instance = source.GetComponentInParent<MapInstance>();
		return ChangeMap( instance, origin, Networking.IsActive && instance.Scene == Game.ActiveScene );
	}

	internal static (int Level, string Next, string Start, bool Carry) Route( string origin ) =>
		origin switch
		{
	// BEGIN generated campaign routes
			"mount://sote/maps/hoth_campaign.scene" => (4, "mount://sote/maps/echo_campaign.scene", "Echo Base start", false),
			"mount://sote/maps/echo_campaign.scene" => (5, "mount://sote/maps/echo_base_b_combat.scene", "Echo Base start", true),
			"mount://sote/maps/ord_mantell_train.scene" => (10, "mount://sote/maps/ord_mantell_junk.scene", "Junk Heap start", true),
			"mount://sote/maps/gall_campaign.scene" => (15, "mount://sote/maps/gall_cliff_base_b_combat.scene", null, true),
			"mount://sote/maps/swoop_campaign.scene" => (20, "mount://sote/maps/space_freighter_a_campaign.scene", null, true),
			"mount://sote/maps/space_freighter_a_campaign.scene" => (21, "mount://sote/maps/space_freighter_b_campaign.scene", null, true),
			"mount://sote/maps/space_freighter_b_campaign.scene" => (22, "mount://sote/maps/space_freighter_c_campaign.scene", null, true),
			"mount://sote/maps/space_freighter_c_campaign.scene" => (25, "mount://sote/maps/sewer_campaign.scene", null, true),
			"mount://sote/maps/sewer_campaign.scene" => (26, "mount://sote/maps/xizor_palace_campaign.scene", null, true),
			"mount://sote/maps/xizor_palace_campaign.scene" => (27, "mount://sote/maps/xizor_palace_b_campaign.scene", null, true),
			"mount://sote/maps/station_chase_campaign.scene" => (30, "mount://sote/maps/skyhook_campaign.scene", null, false),
	// END generated campaign routes
			_ => (0, null, null, false)
		};

	internal static bool ChangeMap( MapInstance instance, string origin, bool publish, string localOrigin = null )
	{
		if ( !instance.IsValid() || instance.MapName != (localOrigin ?? origin) ) return false;
		var (level, next, start, carry) = Route( origin );
		if ( next == null ) return false;
		try
		{
			if ( SceneFile.Load( next )?.GameObjects is not { Length: > 0 } ) return false;
		}
		catch ( System.Exception error )
		{
			Log.Warning( $"Cannot load {next}: {error.Message}" );
			return false;
		}

		if ( publish && !CampaignDestination.Publish( instance, origin ) ) return false;
		if ( instance.MapName == HothLevel.Campaign )
			instance.GetComponentInChildren<HothMission>()?.LeaveBattle();

		if ( start != null )
		{
			var transfer = instance.GameObject.AddComponent<CampaignTransfer>();
			transfer.map = instance;
			transfer.destination = next;
			transfer.spawnName = start;
			instance.OnMapLoaded += transfer.Arrive;
		}
		if ( carry ) PickupRun.Transfer( instance, level, next );
		instance.MapName = next;
		return true;
	}

	protected override void OnUpdate()
	{
		if ( !map.IsValid() || map.MapName != destination )
		{
			Destroy();
			return;
		}
		if ( (elapsed += Time.Delta) >= LoadTimeout )
		{
			Log.Warning( $"Campaign transfer timed out at {map.MapName}. Check local game data and reconnect." );
			Destroy();
			return;
		}
	}

	void Arrive()
	{
		try
		{
			if ( !map.IsValid() || map.MapName != destination ) return;
			var start = Scene.GetAllComponents<SpawnPoint>().FirstOrDefault( s =>
				s.GameObject.Name == spawnName && s.GetComponentInParent<MapInstance>() == map );
			if ( start.IsValid() ) GallArrival.PlaceLocalPlayers( start, 0 );
		}
		finally
		{
			Destroy();
		}
	}

	protected override void OnDestroy()
	{
		if ( map.IsValid() ) map.OnMapLoaded -= Arrive;
		map = null;
	}
}

// One host-owned destination per active MapInstance. Its network snapshot
// survives the unloading world and is also delivered to joining players.
public sealed class CampaignDestination : Component
{
	[Sync( SyncFlags.FromHost )] internal System.Guid MapId { get; set; }
	[Sync( SyncFlags.FromHost )] internal string First { get; set; }
	[Sync( SyncFlags.FromHost )] internal string Origin { get; set; }
	MapInstance map;
	string applied;
	float retry;

	internal static bool Publish( MapInstance instance, string origin )
	{
		foreach ( var current in instance.Scene.GetAllComponents<CampaignDestination>() )
		{
			if ( current.map != instance || current.MapId != instance.Id ) continue;
			current.Origin = origin;
			current.applied = origin;
			return true;
		}

		var obj = new GameObject( false, "Campaign destination" ) { NetworkMode = NetworkMode.Object };
		var state = obj.AddComponent<CampaignDestination>();
		state.MapId = instance.Id;
		state.map = instance;
		state.First = state.Origin = state.applied = origin;
		if ( obj.NetworkSpawn( new NetworkSpawnOptions { StartEnabled = true, AlwaysTransmit = true,
			OrphanedMode = NetworkOrphaned.Host, OwnerTransfer = OwnerTransfer.Fixed } ) ) return true;
		obj.Destroy();
		return false;
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsActive || Scene != Game.ActiveScene || MapId == default || Origin == null ) return;
		if ( map == null )
		{
			if ( Scene.Directory.FindComponentByGuid( MapId ) is not MapInstance found || !found.IsValid() ) return;
			map = found;
		}

		string next = CampaignTransfer.Route( Origin ).Next;
		if ( !map.IsValid() || map.Id != MapId || next == null ||
			Networking.IsHost && applied == Origin && map.MapName != next )
		{
			if ( Networking.IsHost ) GameObject.Destroy();
			return;
		}
		if ( applied == Origin ) return;
		if ( map.MapName == next ) { applied = Origin; return; }
		if ( (retry -= Time.Delta) > 0 ) return;
		// A guest may still be several sections behind. Accept only origins
		// actually traversed by this host on the same directed campaign route.
		string cursor = First;
		bool reached = false;
		while ( cursor != null && cursor != Origin )
		{
			if ( cursor == map.MapName ) reached = true;
			cursor = CampaignTransfer.Route( cursor ).Next;
		}
		if ( map.MapName != Origin && (!reached || cursor == null) ) return;
		if ( CampaignTransfer.ChangeMap( map, Origin, false, map.MapName ) ) applied = Origin;
		else retry = 2;
	}
}
