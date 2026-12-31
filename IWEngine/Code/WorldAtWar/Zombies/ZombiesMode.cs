namespace IWEngine.WorldAtWar;

/// <summary>What the rounds are up to.</summary>
public enum RoundPhase { Off, Break, Fight, Over }

/// <summary>Rounds of zombies that keep getting stronger, with points to spend. The host runs it, everyone else gets told.</summary>
[Hide]
public sealed partial class ZombiesMode : GameObjectSystem<ZombiesMode>, Component.IDamageable.IEvents
{
	// Not saved, so that nobody's next game starts with a horde
	[Title( "Zombies Mode" ), Group( "World at War" ), Order( -10 )]
	[ConVar( "waw.zombies", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting, Help = "Start the rounds: survive waves of zombies that keep getting stronger. Turn it off to stop. Best on one of the World at War maps." )]
	public static bool Enabled { get; set; }

	[Title( "First Round" ), Group( "World at War" ), Order( -9 ), Range( 1, 50 ), Step( 1 )]
	[ConVar( "waw.first_round", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "The round that Zombies Mode starts with." )]
	public static int FirstRound { get; set; } = 1;

	[Title( "Zombies Gun Limit" ), Group( "World at War" ), Order( -8 )]
	[ConVar( "waw.gun_limit", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "In Zombies Mode, carry two guns, a knife and grenades instead of the Sandbox weapon list, with the keys of the original: 1, 2 and the wheel switch, V is the knife, G throws a grenade, 4 a Monkey Bomb, 5 puts down a Bouncing Betty and F buys." )]
	public static bool ClassicRules { get; set; } = true;

	[Title( "Zombies HUD" ), Group( "World at War" ), Order( -7 )]
	[ConVar( "waw.hud", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "In Zombies Mode, show the screen of the original game instead of Sandbox's." )]
	public static bool ClassicHud { get; set; } = true;

	public RoundPhase Phase { get => (RoundPhase)SentPhase; private set => SentPhase = (int)value; }
	// Only the engine's own types can be sent to other players
	[Sync( SyncFlags.FromHost )] int SentPhase { get; set; }
	[Sync( SyncFlags.FromHost )] public int Round { get; private set; }

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;

	internal bool IsPlaying => Phase is RoundPhase.Fight or RoundPhase.Break;
	/// <summary>Whether there are rounds going on.</summary>
	internal static bool IsRunning => Current is { Phase: not RoundPhase.Off };
	/// <summary>Whether players are held to what the original game lets them carry and do.</summary>
	internal static bool Restricts => ClassicRules && IsRunning;
	internal PlayerController Me => Scene.GetAllComponents<PlayerController>().FirstOrDefault( x => !x.IsProxy );

	public ZombiesMode( Scene scene ) : base( scene )
	{
		Listen( Stage.StartUpdate, -1003, ReadLobby, "World at War lobby" );
		Listen( Stage.StartUpdate, -1002, ReadMenu, "World at War menu" );
		Listen( Stage.StartUpdate, -1001, TellCharacter, "World at War characters" );
		Listen( Stage.FinishUpdate, 1000, ReleaseKeys, "World at War lobby" );
		Listen( Stage.StartFixedUpdate, -1001, HoldKeys, "World at War lobby" );
		Listen( Stage.FinishFixedUpdate, 1000, ReleaseKeys, "World at War lobby" );
		Listen( Stage.PrepareRender, 3, DrawLoading, "World at War loading" );
		Listen( Stage.PrepareRender, 4, DrawLobby, "World at War lobby" );
		Listen( Stage.StartUpdate, -1000, ReadKeys, "World at War keys" );
		Listen( Stage.StartFixedUpdate, -1000, Silence, "World at War keys" );
		Listen( Stage.StartUpdate, -999, HoldFire, "World at War hands" );
		Listen( Stage.StartFixedUpdate, -999, HoldFire, "World at War hands" );
		Listen( Stage.PrepareRender, -1, Watch, "World at War spectators" );
		Listen( Stage.PrepareRender, 2, PlaceHands, "World at War hands" );
		Listen( Stage.PrepareRender, 1, ShowTrip, "World at War teleporters" );
		Listen( Stage.StartFixedUpdate, 0, Run, "World at War zombies" );
		Listen( Stage.PrepareRender, 0, Draw, "World at War rounds display" );
	}

	/// <summary>Everyone who can be bitten.</summary>
	internal static IEnumerable<PlayerController> Alive( Scene scene ) => scene.GetAllComponents<PlayerController>().Where( x => Sandbox.Npcs.BaseNpc.IsLiveTarget( x.GameObject ) );

	void Run()
	{
		if ( Scene.IsEditor ) return;
		if ( Phase != RoundPhase.Off ) PrepareHorde();
		HumPowers();
		FollowTune();
		if ( !Networking.IsHost ) return;
		TendPlayers();
		TendDowns();
		TendDrinks();
		TendBox();
		TendPads();
		TendSecrets();
		TendVoices();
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
		TendHounds();
		if ( IsPlaying ) CheckForSurvivors();
	}

	/// <summary>Let everyone hear something, wherever they are.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Announce( string sound ) => Mount?.Sounds?.PlayFlat( sound );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void AnnounceAt( string sound, Vector3 place ) => Mount?.Sounds?.PlayAt( sound, place );
}
