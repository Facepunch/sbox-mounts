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
	string retryOrigin;
	float retry, elapsed;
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
		if ( !ChangeMap( instance, origin ) ) return false;
		if ( Networking.IsActive && instance.Scene == Game.ActiveScene )
			NotifyGuests( instance.Id, origin );
		return true;
	}

	// MapName is a local property. Only the host accepts the mission event.
	// Resolve in this scene so a late message cannot target a removed instance.
	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable | NetFlags.SendImmediate )]
	static void NotifyGuests( System.Guid id, string origin )
	{
		if ( Networking.IsHost ) return;
		if ( Game.ActiveScene?.Directory.FindComponentByGuid( id ) is not MapInstance instance )
		{
			Log.Warning( $"Campaign transfer ignored for missing map instance {id}" );
			return;
		}
		if ( !instance.IsValid() || instance.MapName != origin || ChangeMap( instance, origin ) ) return;

		// Retry only the authorized transition on this exact guest instance.
		if ( instance.GameObject.GetComponent<CampaignTransfer>() is { retryOrigin: not null } ) return;
		var pending = instance.GameObject.AddComponent<CampaignTransfer>();
		pending.map = instance;
		pending.retryOrigin = origin;
		pending.retry = 2;
		Log.Warning( $"Campaign destination unavailable from {origin}. Retrying locally." );
	}

	static bool ChangeMap( MapInstance instance, string origin )
	{
		if ( !instance.IsValid() || instance.MapName != origin ) return false;
		(int level, string next, string start, bool carry) = origin switch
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

		if ( origin == HothLevel.Campaign )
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
		if ( !map.IsValid() || map.MapName != (retryOrigin ?? destination) ||
			retryOrigin != null && (Networking.IsHost || !Networking.IsActive) )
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
		if ( retryOrigin != null && (retry -= Time.Delta) <= 0 )
		{
			retry = 2;
			if ( ChangeMap( map, retryOrigin ) ) Destroy();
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
