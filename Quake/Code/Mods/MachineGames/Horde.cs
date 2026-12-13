using static Quake.Mods.MachineGames.HordeStart;

namespace Quake.Mods.MachineGames;

[Hide]
public sealed partial class Horde : Component
{
	[Property] public Dictionary<string, string> Monsters { get; set; }
	[Property] public LevelTransition Level { get; set; }
	[Property] public Doo OnMonsterKilled { get; set; }
	[Property] public Doo OnWave { get; set; }
	[Sync( SyncFlags.FromHost )] public int Wave { get; private set; }
	private readonly List<Monster> spawned = [];
	private readonly List<PlayerController> players = [];
	private readonly List<HordeStart> candidates = [];
	private int fodder, elites, bosses;
	[Property] public CenterMessage Display { get; set; }
	[Property] public string Fight { get; set; }
	[Property] public string BossWave { get; set; }
	[Property] public string Cue { get; set; }
	private bool army;
	private int countdown;
	private TimeUntil next;
	private enum Stage { Prepare, Countdown, Spawn, Check }
	private Stage stage;

	public void CheckWave()
	{
		if ( Networking.IsHost && stage == Stage.Check ) next = 0;
	}

	protected override void OnStart() => next = 11;

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || next > 0 ) return;
		next = 1;
		players.Clear();
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
			if ( !DamageRules.IsDead( player ) ) players.Add( player );
		if ( players.Count == 0 ) return;
		var skill = Level.IsValid() ? Level.Skill : Skill.Normal;
		if ( stage == Stage.Prepare )
		{
			Wave++;
			RestockItems();
			int difficulty = Wave + (skill == Skill.Nightmare ? 6 : skill == Skill.Hard ? 3 : 0);
			float scalar = players.Count switch { 1 => 1, 2 => 1.25f, 3 => 1.5f, _ => 2 };
			army = difficulty % 3 == 1;
			bosses = difficulty % 3 == 0 ? (difficulty + 1) / 4 : skill > Skill.Normal && !army && difficulty > 9 ? (difficulty + 1) / 8 : 0;
			elites = (int)(((difficulty + 1) / 3 - bosses / 2) * scalar);
			fodder = (int)((difficulty + 2 - bosses * 2 - elites) * scalar);
			RunDoo( OnWave, c => c.SetArgument( "user", GameObject ) );
			stage = Stage.Countdown;
			countdown = 3;
			Announce( "3" );
			return;
		}
		if ( stage == Stage.Countdown )
		{
			if ( --countdown > 0 )
			{
				Announce( countdown.ToString() );
				return;
			}
			Announce( Wave % 3 == 0 ? BossWave : Fight );
			stage = Stage.Spawn;
		}
		if ( stage == Stage.Check )
		{
			spawned.RemoveAll( x => !x.IsValid() || x.Health <= 0 );
			if ( spawned.Count <= (Wave < 3 || Wave % 3 == 0 ? 0 : 5) )
			{
				stage = Stage.Prepare;
				next = Wave % 3 == 0 ? 20 : 0;
				if ( Wave % 3 == 0 ) SpawnKey();
			}
			else next = 10;
			return;
		}

		var (kind, squad) = ChooseSquad( skill );
		var spot = ChooseStart( kind );
		if ( spot is null && kind != Kind.Ground ) spot = ChooseStart( Kind.Ground );
		if ( spot is null ) return;
		spot.Use();
		ShowSpawn( spot.WorldPosition );
		foreach ( var member in squad )
		{
			if ( !Monsters.TryGetValue( member.Name, out var path ) || PrefabFile.Load( path ) is not { } prefab ) continue;
			var go = GameObject.Clone( prefab, new Transform( spot.WorldPosition + new Vector3( member.X, member.Y, member.Z ), spot.WorldRotation ) );
			if ( go.GetComponent<Monster>() is not { } npc ) { go.Destroy(); continue; }
			npc.OnKilled = OnMonsterKilled;
			if ( npc is not Zombie )
			{
				npc.Level = Level;
				if ( Level.IsValid() ) Level.TotalMonsters++;
				spawned.Add( npc );
			}
			if ( Networking.IsActive ) go.NetworkSpawn();
			if ( npc.GetComponent<BoxCollider>() is { } hull )
				Telefrag.Place( go, go.WorldPosition, BBox.FromPositionAndSize( hull.Center, hull.Scale ), false, duration: 0.01f );
			if ( npc.IsValid() && npc.Health > 0 ) npc.Wake( Game.Random.FromList( players ).GameObject );
		}
		if ( fodder > 0 ) fodder--;
		else if ( elites > 0 ) elites--;
		else bosses--;
		if ( fodder + elites + bosses <= 0 ) { stage = Stage.Check; next = 30; }
		else next = Game.Random.Float( 2, 3 );
	}

	private HordeStart ChooseStart( Kind group )
	{
		candidates.Clear();
		foreach ( var start in Scene.GetAllComponents<HordeStart>() )
			if ( start.Group == group && start.Available( players ) ) candidates.Add( start );
		return Game.Random.FromList( candidates );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void Announce( string message )
	{
		if ( Application.IsHeadless ) return;
		if ( Display.IsValid() && !string.IsNullOrEmpty( message ) ) Display.Show( message );
		MapAudio.PlayNonSpatial( Cue );
	}

	private readonly record struct Member( string Name, int X = 0, int Y = 0, int Z = 0 );
	private (Kind, Member[]) ChooseSquad( Skill skill )
	{
		bool easy = skill == Skill.Easy;
		float roll = Game.Random.Float();
		if ( army && fodder > 0 ) return roll switch
		{
			< .25f => (Kind.Ranged, easy ? [new("army",-40),new("army",40)] : [new("army",0,-40),new("army",40,40),new("army",-40,40)]),
			< .5f => (Kind.Ranged, [new("dog",44),new("army",-40,-40),new("army",-40,40)]),
			< .875f => (Kind.Ranged, easy ? [new("dog",0,-44)] : [new("dog",0,-44),new("dog",0,44)]),
			_ => (Kind.Ranged, [new("enforcer")])
		};
		if ( army ) return roll < .75f ? (Kind.Ranged, easy ? [new("enforcer")] : [new("enforcer",40),new("enforcer",-40)]) : (Kind.Ranged,[new("ogre")]);
		if ( fodder > 0 ) return roll switch
		{
			< .5f => (Kind.Ground, easy ? [new("knight",40)] : [new("knight",40),new("knight",-40)]),
			< .75f => (Kind.Ground,[new("zombie",40),new("zombie",-40)]),
			_ => (Kind.Flying,[new("wizard")])
		};
		if ( elites > 0 ) return roll switch
		{
			< .25f => (Kind.Ground,easy ? [new("hell_knight",0,40)] : [new("hell_knight",0,40),new("hell_knight",0,-40)]),
			< .5f => (Kind.Ground,[new("hell_knight",40),new("knight",-40,40),new("knight",-40,-40)]),
			< .75f => (Kind.Ranged,[new("ogre")]),
			_ => (Kind.Flying,easy ? [new("wizard",40,40,40),new("wizard",-40,40,40)] : [new("wizard",40,40,40),new("wizard",-40,40,40),new("wizard",-40,-40,40)])
		};
		if ( roll < 1f / 3 ) return (Kind.Boss,[new("shambler")]);
		if ( roll >= 2.5f / 3 ) return (Kind.Boss,[new("shalrath")]);
		var demon = skill == Skill.Nightmare && Game.Random.Float() > .8f ? "shambler" : "demon1";
		return (Kind.Ground,easy ? [new(demon)] : [new(demon,40,40),new(demon,-40,-40)]);
	}
}
