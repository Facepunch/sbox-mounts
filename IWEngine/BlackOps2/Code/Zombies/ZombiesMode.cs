namespace BlackOps2;

/// <summary>Who comes in the rounds.</summary>
public enum Horde { TranZit, Nuketown, Hazmat, Mixed }

/// <summary>What the rounds are up to.</summary>
public enum RoundPhase { Off, Break, Fight, Over }

/// <summary>
/// Rounds of zombies that keep getting stronger, with points to spend. The host runs it, everyone else gets told.
/// Perks work without rounds as well.
/// </summary>
[Hide]
public sealed partial class ZombiesMode : GameObjectSystem<ZombiesMode>, Component.IDamageable.IEvents
{
	// Not saved, so that nobody's next game starts with a horde
	[Title( "Zombies Mode" ), Group( "Black Ops II" ), Order( -10 )]
	[ConVar( "bo2.zombies", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting, Help = "Start the rounds: survive waves of zombies that keep getting stronger. Turn it off to stop." )]
	public static bool Enabled { get; set; }

	[Title( "First Round" ), Group( "Black Ops II" ), Order( -9 ), Range( 1, 50 ), Step( 1 )]
	[ConVar( "bo2.first_round", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "The round that Zombies Mode starts with." )]
	public static int FirstRound { get; set; } = 1;

	[Title( "Rounds Zombies" ), Group( "Black Ops II" ), Order( -8 )]
	[ConVar( "bo2.horde", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "Which zombies come in Zombies Mode." )]
	public static Horde Horde { get; set; } = Horde.TranZit;

	[Title( "Place Machines" ), Group( "Black Ops II" ), Order( -7 )]
	[ConVar( "bo2.machines", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "Put perk machines, the Pack-a-Punch, guns on the walls and a mystery box near the players when Zombies Mode starts." )]
	public static bool PlacesMachines { get; set; } = true;

	// Both only matter while the rounds go on
	[Title( "Zombies Gun Limit" ), Group( "Black Ops II" ), Order( -7 )]
	[ConVar( "bo2.gun_limit", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "In Zombies Mode, carry two guns (three with Mule Kick) and a knife instead of the Sandbox weapon list, with the keys and movement of the original: 1, 2 and the wheel switch, V is the knife, G throws a grenade, 4 a Monkey Bomb, 5 takes out a Claymore, F buys, C crouches and Ctrl lies down." )]
	public static bool ClassicRules { get; set; } = true;

	[Title( "Zombies HUD" ), Group( "Black Ops II" ), Order( -7 )]
	[ConVar( "bo2.hud", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "In Zombies Mode, show the screen of the original game instead of Sandbox's." )]
	public static bool ClassicHud { get; set; } = true;

	[Title( "Spawned Zombies Round" ), Group( "Black Ops II" ), Order( -6 ), Range( 1, 50 ), Step( 1 )]
	[ConVar( "bo2.spawn_round", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "How strong zombies from the spawn menu are, as if it was this round: 150 health in round 1, 550 in round 5, 1045 in round 10." )]
	public static int SpawnRound { get; set; } = 5;

	public RoundPhase Phase { get => (RoundPhase)SentPhase; private set => SentPhase = (int)value; }
	// Only the engine's own types can be sent to other players
	[Sync( SyncFlags.FromHost )] int SentPhase { get; set; }
	[Sync( SyncFlags.FromHost )] public int Round { get; private set; }

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;

	/// <summary>The round that a zombie from the spawn menu belongs to.</summary>
	internal static int CurrentRound => Current is { Phase: not RoundPhase.Off } mode ? Math.Max( 1, mode.Round ) : SpawnRound;

	public ZombiesMode( Scene scene ) : base( scene )
	{
		Listen( Stage.StartUpdate, -1003, ReadLobby, "Black Ops II lobby" );
		Listen( Stage.PrepareRender, 3, DrawLoading, "Black Ops II loading" );
		Listen( Stage.PrepareRender, 4, DrawLobby, "Black Ops II lobby" );
		Listen( Stage.StartUpdate, -1002, ReadDebug, "Black Ops II debug menu" );
		Listen( Stage.PrepareRender, 0, DrawPerks, "Black Ops II perks" );
		Listen( Stage.PrepareRender, 2, DrawFade, "Black Ops II fades" );
		Listen( Stage.PrepareRender, 1, DrawDebug, "Black Ops II debug menu" );
		Listen( Stage.StartUpdate, -1001, ReadMenu, "Black Ops II menu" );
		Listen( Stage.FinishUpdate, 1000, ReleaseKeys, "Black Ops II menu" );
		Listen( Stage.StartFixedUpdate, -1001, HoldKeys, "Black Ops II menu" );
		Listen( Stage.FinishFixedUpdate, 1000, ReleaseKeys, "Black Ops II menu" );
		Listen( Stage.StartUpdate, -1000, ReadKeys, "Black Ops II keys" );
		Listen( Stage.StartFixedUpdate, -1000, Silence, "Black Ops II keys" );
		Listen( Stage.StartUpdate, -999, HoldFire, "Black Ops II hands" );
		Listen( Stage.StartFixedUpdate, -999, HoldFire, "Black Ops II hands" );
		Listen( Stage.PrepareRender, -1, ShowLastStand, "Black Ops II last stand" );
		Listen( Stage.StartFixedUpdate, 0, Run, "Black Ops II zombies" );
		Listen( Stage.PrepareRender, 0, Draw, "Black Ops II rounds display" );
	}

	/// <summary>Everyone who can be bitten.</summary>
	internal static IEnumerable<PlayerController> Alive( Scene scene ) => scene.GetAllComponents<PlayerController>().Where( x => Sandbox.Npcs.BaseNpc.IsLiveTarget( x.GameObject ) );

	void Run()
	{
		if ( Scene.IsEditor || _leaving ) return;
		if ( Phase != RoundPhase.Off ) PrepareHorde();
		TendSong();
		if ( !Networking.IsHost ) return;
		TendCheats();
		TendDrinks();
		TendPlayers();
		TendDowns();
		TendEvents();
		if ( !Enabled || Mount is not { IsMounted: true } )
		{
			if ( Phase != RoundPhase.Off ) Stop();
			return;
		}
		switch ( Phase )
		{
			case RoundPhase.Off when Alive( Scene ).Any() && IsMapReady && IsEveryoneHere:
				Begin();
				break;
			case RoundPhase.Break when _wait:
				StartRound();
				break;
			case RoundPhase.Fight:
				Fight();
				break;
			case RoundPhase.Over when _wait && _ends:
				Enabled = false;
				break;
			case RoundPhase.Over when _wait && Alive( Scene ).Any():
				Begin();
				break;
		}
		if ( Phase is RoundPhase.Break or RoundPhase.Fight ) CheckForSurvivors();
		TendArrivals();
		TendCharges();
	}

	/// <summary>Let everyone hear something, wherever they are.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Announce( string sound ) => Mount?.Sounds?.PlayFlat( sound );
}
