using System;
using System.Collections.Generic;
using static System.Math;

namespace Wolf3D;

// DOS coordinates are unmirrored 16.16, including the destination reservation.
internal sealed partial class DosWorld
{
	internal const int F = 65536;
	static readonly byte[] RandomTable = [
		0, 8, 109, 220, 222, 241, 149, 107, 75, 248, 254, 140, 16, 66, 74, 21,
		211, 47, 80, 242, 154, 27, 205, 128, 161, 89, 77, 36, 95, 110, 85, 48,
		212, 140, 211, 249, 22, 79, 200, 50, 28, 188, 52, 140, 202, 120, 68, 145,
		62, 70, 184, 190, 91, 197, 152, 224, 149, 104, 25, 178, 252, 182, 202, 182,
		141, 197, 4, 81, 181, 242, 145, 42, 39, 227, 156, 198, 225, 193, 219, 93,
		122, 175, 249, 0, 175, 143, 70, 239, 46, 246, 163, 53, 163, 109, 168, 135,
		2, 235, 25, 92, 20, 145, 138, 77, 69, 166, 78, 176, 173, 212, 166, 113,
		94, 161, 41, 50, 239, 49, 111, 164, 70, 60, 2, 37, 171, 75, 136, 156,
		11, 56, 42, 146, 138, 229, 73, 146, 77, 61, 98, 196, 135, 106, 63, 197,
		195, 86, 96, 203, 113, 101, 170, 247, 181, 113, 80, 250, 108, 7, 255, 237,
		129, 226, 79, 107, 112, 166, 103, 241, 24, 223, 239, 120, 198, 58, 60, 82,
		128, 3, 184, 66, 143, 224, 145, 224, 81, 206, 163, 45, 63, 90, 168, 114,
		59, 33, 159, 95, 28, 139, 123, 98, 125, 196, 15, 70, 194, 253, 54, 14,
		109, 226, 71, 17, 161, 93, 186, 87, 244, 138, 20, 52, 123, 251, 26, 36,
		17, 46, 52, 231, 232, 76, 31, 221, 84, 37, 216, 165, 212, 106, 197, 242,
		98, 43, 39, 175, 254, 145, 190, 84, 118, 222, 187, 136, 120, 163, 236, 249
	];
	int index;
	internal int Next() => RandomTable[index = (index + 1) & 255];
	internal static int Cell( int x, int y ) => (uint)x < 64 && (uint)y < 64 ? y * 64 + x : -1;
	internal static int Logical( int x, int y ) => Cell( 63 - x, y );
	internal readonly ushort[] Map;
	readonly ushort[] areas;
	readonly ulong[] links = new ulong[37];
	readonly Actor[] occupied;
	internal readonly int[] Doors;
	readonly List<int> portals = [];
	internal readonly List<Actor> Actors = [];
	internal readonly List<Player> Players = [];
	internal Action<int> Open;
	internal Action<Actor, Player, int, bool> Attack;
	internal Action<Actor, Player, Missile> Launch;
	internal int Impact( DosProjectile p ) => p.Damage( Next() ) >> (difficulty == 0 ? 2 : 0);
	internal Action<Actor, int> Voice { get; set; }
	// sv_wolf3d_dos_ai.FindSight reads scene.dosFrame.madeNoise once per group.
	internal bool Noise, IgnorePlayers;
	internal bool ExitAt( int cell, float height ) => (uint)cell < 4096 && height >= -8 && height <= ClassicMap.Height && Map[cell + 4096] == 99;
	readonly int difficulty;
	internal readonly bool Spear;
	internal sealed class Player
	{
		internal int X, Y;
		internal bool Running;
		internal int Tile => Cell( X >> 16, Y >> 16 );
	}

	internal DosWorld( int skill, int seed, bool spear = false )
	{
		Spear = spear;
		difficulty = skill;
		index = seed;
	}
	internal DosWorld( ushort[] cells, int skill, int seed, bool spear = false ) : this( skill, seed, spear )
	{
		Map = cells;
		areas = new ushort[4096];
		occupied = new Actor[4096];
		Doors = new int[4096];
		Array.Copy( cells, areas, 4096 );
		for ( int i = 0; i < 4096; i++ )
			if ( cells[i] is >= 90 and <= 101 )
			{
				portals.Add( i );
				areas[i] = areas[i - Axis( i )];
			}
		int[] offsets = [1, -64, 64, -1];
		for ( int i = 0; i < 4096; i++ )
			if ( cells[i] == 106 )
				foreach ( int delta in offsets )
					if ( areas[i + delta] >= 107 ) areas[i] = areas[i + delta];
		Connect();
		for ( int y = 0; y < 64; y++ )
			for ( int x = 0; x < 64; x++ )
			{
				int i = Logical( x, y );
				if ( !Spawn( cells[i + 4096], skill, out Kind kind, out int pose, spear ) ) continue;
				var a = new Actor( this, i, kind, pose );
				Actors.Add( a );
				if ( !a.Ghost ) occupied[a.Tile] = a;
			}
	}

	internal static bool Spawn( int code, int skill, out Kind kind, out int pose, bool spear = false )
	{
		if ( spear && code is 106 or 107 or 125 or 142 or 143 or 161 )
		{
			kind = code switch { 106 => Kind.Spectre, 107 => Kind.Angel, 125 => Kind.Trans, 142 => Kind.Ubermutant, 143 => Kind.Wilhelm, _ => Kind.DeathKnight };
			pose = 0;
			return true;
		}
		if ( code == 160 ) { kind = Kind.FakeHitler; pose = 1; return true; }
		if ( code == 178 ) { kind = Kind.Hitler; pose = 3; return true; }
		if ( code == 196 ) { kind = Kind.Schabbs; pose = 3; return true; }
		if ( code == 215 ) { kind = Kind.Giftmacher; pose = 1; return true; }
		if ( code == 179 ) { kind = Kind.Fatface; pose = 3; return true; }
		if ( code == 214 ) { kind = Kind.Hans; pose = 3; return true; }
		if ( code == 197 ) { kind = Kind.Gretel; pose = 1; return true; }
		if ( code is >= 224 and <= 227 ) { kind = Kind.Blinky + (code - 224); pose = 0; return true; }
		if ( code >= 216 )
		{
			kind = Kind.Mutant;
			int group = (code - 216) / 18;
			pose = code - 216 - 18 * group;
			return group <= 2 && pose < 8 && (group == 0 || skill > group);
		}
		int tier = code >= 180 ? 2 : code >= 144 ? 1 : 0;
		code -= tier * 36;
		kind = code >= 134 ? Kind.Dog : code >= 126 ? Kind.SS : code >= 116 ? Kind.Officer : Kind.Guard;
		pose = code - (kind == Kind.Dog ? 134 : kind == Kind.SS ? 126 : kind == Kind.Officer ? 116 : 108);
		return (uint)pose < 8 && (tier == 0 || skill > tier);
	}

	int Axis( int i ) => Map[i] % 2 == 0 ? 1 : 64;
	int Area( int i ) => i < 0 ? -1 : areas[i] - 107;
	internal void Push( int i, int from )
	{
		Map[i] = from < 0 ? (byte)1 : (areas[i] = areas[from]);
	}
	internal void Door( int i, int value )
	{
		bool changed = (Doors[i] == 0) != (value == 0);
		Doors[i] = value;
		if ( changed ) Connect();
	}
	void Connect()
	{
		for ( int j = 0; j < links.Length; j++ ) links[j] = 1UL << j;
		foreach ( int i in portals )
		{
			if ( Doors[i] == 0 ) continue;
			int a = Area( i - Axis( i ) ), b = Area( i + Axis( i ) );
			if ( (uint)a >= 37 || (uint)b >= 37 ) continue;
			ulong union = links[a] | links[b];
			for ( int j = 0; j < links.Length; j++ )
				if ( (union & (1UL << j)) != 0 ) links[j] = union;
		}
	}
	bool Linked( int a, Player p )
	{
		int b = Area( p.Tile );
		return (uint)a < 37 && (uint)b < 37 && (links[a] & (1UL << b)) != 0;
	}
	internal Actor AddMutant( int x, int y, int facing )
	{
		int tile = Cell( x >> 16, y >> 16 );
		if ( tile < 0 ) return null;
		var actor = new Actor( this, tile, Kind.Mutant, 0 )
		{
			X = x,
			Y = y,
			Dir = facing,
			Facing = facing,
			Transformed = true
		};
		Actors.Add( actor );
		occupied[tile] ??= actor;
		return actor;
	}

	// Scene removal is silent. Preserve the floor totals after releasing the
	// actor and its reservation, without invoking death actions on a lost owner.
	internal int RemovedPlacements { get; private set; }
	internal void Retire( Actor actor )
	{
		if ( !Actors.Remove( actor ) || actor.Free ) return;
		if ( !actor.Transformed ) RemovedPlacements++;
		if ( occupied[actor.Tile] == actor ) occupied[actor.Tile] = null;
	}

	internal bool SpawnWall( int i ) => i < 0 || Wall( i ) || Portal( i ) && Doors[i] != 65535;
	internal bool Reserved( int i ) => i >= 0 && occupied[i] != null;
	internal bool ProjectileWall( int i ) => i >= 0 && Wall( i ) && Map[i] != 21 && Map[i + 4096] != 98;
	bool Wall( int i ) => i < 0 || Map[i] is > 0 and < 90 or > 101 and < 106;
	bool Portal( int i ) => Map[i] is >= 90 and <= 101;

	// C.Line checks both intercept families, wrapping the accumulator as a signed short.
	internal bool Line( int x, int y, int u, int v ) =>
		Cross( x >> 8, y >> 8, u >> 8, v >> 8, false ) && Cross( y >> 8, x >> 8, v >> 8, u >> 8, true );
	bool Cross( int x, int y, int u, int v, bool swap )
	{
		int start = x >> 8, end = u >> 8;
		if ( start == end ) return true;
		int step = end > start ? 1 : -1;
		int slope = Clamp( (v - y) * 256 / Abs( u - x ), -32767, 32767 );
		int partial = step == 1 ? 256 - (x & 255) : x & 255;
		int frac = (short)(y + ((slope * partial) >> 8));
		for ( int k = start + step; k != end + step; k += step )
		{
			int i = swap ? Cell( frac >> 8, k ) : Cell( k, frac >> 8 );
			frac = (short)(frac + slope);
			if ( Wall( i ) || Portal( i ) && ((frac - slope / 2) & 65535) > Doors[i] ) return false;
		}
		return true;
	}

	internal enum Kind { Guard, Dog, SS, Hans, Officer, Mutant, Gretel, Blinky, Clyde, Pinky, Inky, Schabbs, Giftmacher, Fatface, FakeHitler, Hitler, HitlerReal, Trans, Wilhelm, Ubermutant, DeathKnight, Angel, Spectre }

	// Shared ActorDefs and dos_motion_data rows. The component keeps only
	// a spawn tile, while each independent DOS cursor resolves one profile.
	internal sealed record ActorProfile( string Name, int Width, float HeightScale, int Stand, int Last,
		int Points, int Range, int Chase, int Spot, int Shot, int Death, int Drop, float Side, float Up,
		int Pain, int Die, int Dead, int DeathTics, bool Boss = false );
	static ActorProfile GhostProfile( string name, int frame ) =>
		new( name, 32, 1, frame, frame + 1, 0, 700, 1, -1, -1, -1, -1, 0, 0, 0, 0, 0, 0 );
	// Hot reload must pick up changed sprite ranges for scene preload and live actors.
#if !OFFLINE
	[Sandbox.SkipHotload]
#endif
	static readonly ActorProfile[] Profiles = [
		new("Guard",35,.763f,50,98,100,600,3,0,21,-1,52,-.5f,2.5f,90,91,95,15),
		new("Dog",32,.553f,99,137,200,700,2,1,29,16,-1,0,0,99,131,134,15),
		new("SS Guard",42,.878f,138,186,500,700,4,7,11,20,52,5.41f,-7.22f,178,179,183,15),
		new("Hans Grosse",72,1,296,306,5000,700,3,8,10,9,20,21,0,0,304,303,15,true),
		new("Officer",32,.814f,238,287,400,650,5,27,21,28,52,3.5f,6,278,279,284,11),
		new("Mutant",32,.751f,187,237,700,550,3,-1,21,17,52,-.5f,-4,227,228,233,7),
		new("Gretel Grosse",72,1,385,395,5000,700,3,43,21,44,20,21,0,0,393,392,15,true),
		GhostProfile("Blinky",288),GhostProfile("Clyde",292),GhostProfile("Pinky",290),GhostProfile("Inky",294),
		new("Dr. Schabbs",67,.933f,307,320,5000,650,3,25,72,24,-1,0,0,0,313,316,10,true),
		new("Otto Giftmacher",67,.933f,360,384,5000,650,3,37,149,36,-1,0,0,0,366,369,12,true),
		new("General Fettgesicht",67,.933f,396,407,5000,700,3,38,149,45,-1,-20,-4,0,404,407,12,true),
		new("Fake Hitler",32,.799f,321,333,2000,650,3,23,133,26,-1,0,0,0,328,333,10,true),
		new("Mecha-Hitler",82,1,334,344,5000,750,3,18,10,33,-1,30,20,0,342,341,10,true),
		new("Hitler",62,.870f,345,359,5000,800,5,18,10,19,-1,19,-12,0,353,352,10,true),
		new("Trans Grosse",72,1,326,336,5000,700,3,29,17,30,20,21,0,0,334,333,15,true),
		new("Barnacle Wilhelm",67,.933f,337,348,5000,700,4,31,17,32,20,-21,-5,0,345,348,10,true),
		new("Ubermutant",72,1,349,361,5000,700,6,-1,17,33,20,-.5f,0,0,357,361,15,true),
		new("Death Knight",72,1,362,376,5000,750,4,34,17,35,20,26,0,0,370,376,10,true),
		new("Angel of Death",72,1,385,400,5000,800,3,36,133,37,-1,0,0,0,393,400,10,true),
		new("Spectre",47,.909f,377,384,200,700,1,67,-1,126,-1,0,0,0,381,384,10,true)
	];
	internal static int ProfileCount => Profiles.Length;
	internal static ActorProfile Profile( Kind kind ) => Profiles[(int)kind];
	internal enum Mode { Stand, Path, Chase, Shoot, Pain, Die, Dead }
	internal sealed class Actor
	{
		static readonly int[] DX = [1, 1, 0, -1, -1, -1, 0, 1, 0], DY = [0, -1, -1, -1, 0, 1, 1, 1, 0];
		static readonly int[] Path = [20, 5, 15, 20, 5, 15], Chase = [10, 3, 8, 10, 3, 8], Walk = [0, 0, 8, 16, 16, 24];
		// dos_motion_data.attackProgram and ActorDefs burst art. Only the
		// cursor, remaining tics and target belong to an individual actor.
		readonly record struct AttackRow( int Frame, int Tics, bool Fire = false );
		static readonly AttackRow[] GuardAttack = [new( 96, 20 ), new( 97, 20, true ), new( 98, 20 )];
		static readonly AttackRow[] DogAttack = [new( 135, 10 ), new( 136, 10, true ), new( 137, 10 ), new( 135, 10 ), new( 99, 10 )];
		static readonly AttackRow[] SSAttack = [
			new(184,20),new(185,20,true),new(186,10),new(185,10,true),new(186,10),
			new(185,10,true),new(186,10),new(185,10,true),new(186,10)];
		static readonly AttackRow[] OfficerAttack = [new( 285, 6 ), new( 286, 20, true ), new( 287, 10 )];
		static readonly AttackRow[] MutantAttack = [new( 234, 6, true ), new( 235, 20 ), new( 236, 10, true ), new( 237, 20 )];
		static readonly AttackRow[] GretelAttack = [
			new(389,30),new(390,10,true),new(391,10,true),new(390,10,true),
			new(391,10,true),new(390,10,true),new(391,10,true),new(389,10)];
		static readonly AttackRow[] HansAttack = [
			new(300,30),new(301,10,true),new(302,10,true),new(301,10,true),
			new(302,10,true),new(301,10,true),new(302,10,true),new(300,10)];
		static readonly AttackRow[] SchabbsAttack = [new( 311, 30 ), new( 312, 10, true )];
		static readonly AttackRow[] GiftAttack = [new( 364, 30 ), new( 365, 10, true )];
		static readonly AttackRow[] FatAttack = [new(400,30),new(401,10,true),new(402,10,true),
			new(403,10,true),new(402,10,true),new(403,10,true)];
		static readonly AttackRow[] FakeAttack = [
			new(325,8,true),new(325,8,true),new(325,8,true),new(325,8,true),
			new(325,8,true),new(325,8,true),new(325,8,true),new(325,8,true),new(325,8)];
		static readonly AttackRow[] MechaAttack = [
			new(338,30),new(339,10,true),new(340,10,true),new(339,10,true),new(340,10,true),new(339,10,true)];
		static readonly AttackRow[] RealAttack = [
			new(349,30),new(350,10,true),new(351,10,true),new(350,10,true),new(351,10,true),new(350,10,true)];
		static readonly AttackRow[] TransAttack = [
			new(330,30),new(331,10,true),new(332,10,true),new(331,10,true),
			new(332,10,true),new(331,10,true),new(332,10,true),new(330,10)];
		static readonly AttackRow[] WilhelmAttack = [
			new(341,30),new(342,10,true),new(343,10,true),new(344,10,true),new(343,10,true),new(344,10,true)];
		static readonly AttackRow[] UberAttack = [
			new(353,30),new(354,12,true),new(355,12,true),new(356,12,true),new(355,12,true),new(354,12,true),new(353,12)];
		static readonly AttackRow[] KnightAttack = [new( 366, 30 ), new( 367, 10, true ), new( 369, 10, true ), new( 368, 10, true ), new( 369, 10, true )];
		static readonly AttackRow[] AngelAttack = [
			new(389,10),new(390,20,true),new(389,10),new(391,40),new(392,40),new(391,40),
			new(392,40),new(391,40),new(392,40),new(391,40)];
		AttackRow[] Program => Type switch
		{
			Kind.Trans => TransAttack,
			Kind.Wilhelm => WilhelmAttack,
			Kind.Ubermutant => UberAttack,
			Kind.DeathKnight => KnightAttack,
			Kind.Angel => AngelAttack,
			Kind.FakeHitler => FakeAttack,
			Kind.Hitler => MechaAttack,
			Kind.HitlerReal => RealAttack,
			Kind.Schabbs => SchabbsAttack,
			Kind.Giftmacher => GiftAttack,
			Kind.Fatface => FatAttack,
			Kind.Officer => OfficerAttack,
			Kind.Mutant => MutantAttack,
			Kind.Gretel => GretelAttack,
			Kind.Hans => HansAttack,
			Kind.SS => SSAttack,
			Kind.Dog => DogAttack,
			_ => GuardAttack
		};
		static readonly int[] Screams = [12, 13, 13, 34, 35, 40, 41, 42];
		readonly DosWorld w;
		internal readonly int SpawnTile;
		internal bool Transformed { get; init; }
		internal bool Free => SpawnTile < 0;
		internal Func<int, int, bool> Probe { get; set; }
		internal bool CanThink => State == Mode.Chase && (Spectre || Phase is not (1 or 4));
		internal int Speed => Spectre ? 800 : Type == Kind.Ubermutant ? 3000 : (Dog || Ghost ? 1500 : 512) * def.Chase;
		internal static (int X, int Y) Direction( int dir ) => (DX[dir], DY[dir]);
		internal readonly Kind Type;
		internal bool Ghost => Type is >= Kind.Blinky and <= Kind.Inky;
		internal bool Fake => Type == Kind.FakeHitler;
		internal bool Armor => Type == Kind.Hitler;
		internal bool EndsEpisode => Type is Kind.Schabbs or Kind.Giftmacher or Kind.Fatface or Kind.HitlerReal;
		internal bool Spectre => Type == Kind.Spectre;
		internal bool Contact => Ghost || Spectre;
		int relaunches;
		internal bool Runner => Type is Kind.Wilhelm or Kind.DeathKnight or Kind.Angel or Kind.Schabbs or Kind.Giftmacher or Kind.Fatface;
		internal Missile? Payload => Type switch
		{
			Kind.FakeHitler => Missile.Fire,
			Kind.Schabbs => Missile.Needle,
			Kind.Giftmacher => Missile.Rocket,
			Kind.Fatface when Phase == 1 => Missile.Rocket,
			Kind.Wilhelm when Phase == 1 => Missile.SpearRocket,
			Kind.DeathKnight when Phase is 1 or 3 => Missile.HeavyRocket,
			Kind.Angel => Missile.Spark,
			_ => null
		};
		internal bool Dog => Type == Kind.Dog;
		internal bool SS => Type == Kind.SS;
		internal bool Hans => Type == Kind.Hans;
		ActorProfile def => Profile( Type );
		internal bool Boss => def.Boss;
		internal int Points => def.Points;
		internal int ChaseMultiplier => def.Chase;
		int Reaction() => Boss ? 1 : Type == Kind.Officer ? 2 : 1 + w.Next() / (Type is Kind.SS or Kind.Mutant ? 6 : Dog ? 8 : 4);
		internal int AttackCue => SpearGrunt ? Dog ? 21 : SS ? 9 : 17 : def.Shot;
		internal bool FromSpear { get; init; }
		internal bool SpearGrunt => (Free ? FromSpear : w.Spear) && Type is Kind.Guard or Kind.Dog or Kind.SS or Kind.Officer or Kind.Mutant;
		internal int Sprite => Frame + (SpearGrunt ? 4 : 0);
		static ReadOnlySpan<int> SpearScreams => [10, 11, 23, 23, 24, 25, 26, 27, 28];
		internal Func<bool> FreeRevival { get; set; }
		bool CanRevive()
		{
			if ( Free ) return FreeRevival?.Invoke() == true;
			foreach ( var p in w.Players )
				if ( Abs( p.X - X ) <= F && Abs( p.Y - Y ) <= F ) return false;
			for ( int y = (Y - 0x5800) >> 16; y <= (Y + 0x5800) >> 16; y++ )
				for ( int x = (X - 0x5800) >> 16; x <= (X + 0x5800) >> 16; x++ )
				{
					int i = Cell( x, y );
					if ( w.SpawnWall( i ) || ClassicMap.Solid( w.Map[4096 + i], true ) || w.occupied[i] is { Health: > 0 } ) return false;
				}
			return true;
		}
		internal int DropItem( bool automatic ) => Transformed ? -1 : SS && !automatic ? 27 : def.Drop;
		internal int X, Y, Tile, Dir, Facing, Health, Phase, Remaining;
		internal Mode State;
		int area, distance, reaction;
		bool first, ambush;
		Player target;
		internal Actor( DosWorld world, int tile, Kind kind, int pose )
		{
			w = world;
			Type = kind;
			Health = kind switch
			{
				Kind.Hitler => w.difficulty switch { 0 => 800, 1 => 950, 2 => 1050, _ => 1200 },
				Kind.HitlerReal => w.difficulty switch { 0 => 500, 1 => 700, 2 => 800, _ => 900 },
				Kind.FakeHitler => 200 + 100 * w.difficulty,
				Kind.Schabbs => w.difficulty switch { 0 => 850, 1 => 950, 2 => 1550, _ => 2400 },
				Kind.Hans or Kind.Gretel or Kind.Giftmacher or Kind.Fatface => w.difficulty switch { 0 => 850, 1 => 950, 2 => 1050, _ => 1200 },
				Kind.Trans => w.difficulty == 3 ? 1200 : 850 + 100 * w.difficulty,
				Kind.Wilhelm => w.difficulty == 3 ? 1300 : 950 + 100 * w.difficulty,
				Kind.Ubermutant => w.difficulty == 3 ? 1400 : 1050 + 100 * w.difficulty,
				Kind.DeathKnight => w.difficulty == 3 ? 1600 : 1250 + 100 * w.difficulty,
				Kind.Angel => w.difficulty == 3 ? 2000 : 1450 + 100 * w.difficulty,
				Kind.Spectre => w.difficulty == 3 ? 25 : 5 + 5 * w.difficulty,
				Kind.Mutant => w.difficulty switch { 0 => 45, 3 => 65, _ => 55 },
				Kind.Officer => 50,
				Kind.SS => 100,
				Kind.Dog => 1,
				_ => 25
			};
			Tile = SpawnTile = tile;
			if ( Spectre ) Remaining = Max( 1, w.Next() % 10 );
			if ( Free )
			{
				Dir = Facing = pose;
				ambush = Boss;
				if ( Ghost ) { State = Mode.Chase; Remaining = Max( 1, w.Next() % 10 ); }
				return;
			}
			X = (tile % 64) * F + F / 2;
			Y = (tile / 64) * F + F / 2;
			Dir = Facing = Type >= Kind.Trans ? 8 : (pose % 4) * 2;
			area = w.Area( tile );
			ambush = Boss || pose < 4 && w.Map[tile] == 106;
			if ( Ghost )
			{
				State = Mode.Chase;
				Remaining = w.Next() % 10;
			}
			else if ( pose >= 4 )
			{
				State = Mode.Path;
				Remaining = w.Next() % 20;
				Tile += DX[Dir] + DY[Dir] * 64;
				distance = F;
			}
		}

		internal int Frame => State switch
		{
			Mode.Stand or Mode.Chase when Spectre => def.Stand + Phase,
			Mode.Stand => def.Stand,
			Mode.Chase when Ghost => def.Stand + Phase,
			Mode.Path or Mode.Chase => def.Stand + (Boss ? Walk[Phase] / 8 : (Dog ? 0 : 8) + Walk[Phase]),
			Mode.Shoot => Program[Phase].Frame,
			Mode.Pain => def.Pain + (!Dog && Health % 2 == 0 ? 4 : 0),
			Mode.Die when Spectre && Phase >= 3 => def.Dead,
			Mode.Die => def.Die + Phase + (!Boss && Phase == 3 ? 1 : 0),
			_ => def.Dead
		};
		int Duration => State switch
		{
			Mode.Stand or Mode.Chase when Spectre => 10,
			Mode.Die when Spectre && Phase == 3 => 300,
			Mode.Dead when Type == Kind.Angel => 130,
			Mode.Path => Path[Phase],
			Mode.Chase when Armor => Phase is 1 or 4 ? 6 : Chase[Phase],
			Mode.Chase when Type == Kind.HitlerReal => 6 - 2 * (Phase % 3),
			Mode.Chase => Ghost ? 10 : Chase[Phase],
			Mode.Shoot => Program[Phase].Tics,
			Mode.Pain => 10,
			Mode.Die => def.DeathTics,
			_ => 0
		};
		void Enter( Mode mode )
		{
			State = mode;
			Phase = 0;
			Remaining = Duration;
		}
		void Alert()
		{
			if ( def.Spot >= 0 ) w.Voice?.Invoke( this, SpearGrunt && Type == Kind.Officer ? 19 : def.Spot );
			first = true;
			if ( distance < 0 ) distance = 0;
			Enter( Mode.Chase );
		}
		internal void Hit( int damage, Player attacker )
		{
			if ( damage < 0 || Health <= 0 ) return;
			Health = Max( 0, Health - damage );
			if ( Ghost ) return; // KillActor clears shootability without replacing T_Ghosts.
			if ( Health == 0 )
			{
				if ( !Free && w.occupied[Tile] == this ) w.occupied[Tile] = null;
				if ( !Armor ) target = null;
				Enter( Mode.Die );
				if ( Boss ) w.Voice?.Invoke( this, def.Death );
				return;
			}
			if ( State is Mode.Stand or Mode.Path ) Alert();
			if ( attacker != null && !w.IgnorePlayers ) target = attacker;
			if ( !Boss ) Enter( Mode.Pain );
		}
		// InheritDOSMapActor transfers only the live DOS movement and sight fields.
		internal Actor Morph()
		{
			if ( !Armor || State != Mode.Dead ) throw new InvalidOperationException();
			var next = new Actor( w, SpawnTile, Kind.HitlerReal, 0 )
			{
				X = X,
				Y = Y,
				Tile = Tile,
				Dir = Dir,
				Facing = Facing,
				distance = distance,
				area = area,
				first = first,
				target = target,
				ambush = false
			};
			next.Enter( Mode.Chase );
			if ( !Free ) w.occupied[Tile] ??= next;
			return next;
		}
		bool Visible( Player p ) => w.Line( X, Y, p.X, p.Y );
		bool Sight( Player p )
		{
			if ( !w.Linked( area, p ) ) return false;
			int x = p.X - X, y = p.Y - Y;
			if ( !ambush && w.Noise || Abs( x ) < 98304 && Abs( y ) < 98304 ) return true;
			if ( Dir == 2 && y > 0 || Dir == 0 && x < 0 || Dir == 6 && y < 0 || Dir == 4 && x > 0 ) return false;
			return Visible( p );
		}
		Player Find( bool sight, bool throughWalls = false )
		{
			if ( w.IgnorePlayers ) return null;
			Player best = null;
			long nearest = long.MaxValue;
			foreach ( var p in w.Players )
			{
				long x = p.X - X, y = p.Y - Y, d = x * x + y * y;
				if ( d < nearest && (throughWalls || (sight ? Sight( p ) : Visible( p ))) ) { nearest = d; best = p; }
			}
			return best;
		}
		int Range => Max( Abs( Tile % 64 - (target.X >> 16) ), Abs( Tile / 64 - (target.Y >> 16) ) );
		int Bite( bool close ) => close && w.Next() < 180 ? w.Next() >> 4 : 0;
		int Bullet( int distance, bool running )
		{
			int d = SS || Hans ? distance * 2 / 3 : distance;
			return w.Next() < (running ? 160 : 256) - d * 16
			? w.Next() >> (d < 2 ? 2 : d < 4 ? 3 : 4) : 0;
		}
		int ScaleDamage( int amount ) => w.difficulty == 0 ? amount >> 2 : amount;
		internal int ContactDamage( int tics ) => ScaleDamage( tics * 2 );
		internal int OrdinaryDamage( int tiles, bool running, bool close ) =>
			ScaleDamage( Dog ? Bite( close ) : Bullet( tiles, running ) );
		// T_UShoot calls DealDamageToPlayer twice. Baby quarters each hit separately.
		internal int CloseBonus( int tiles ) => Type == Kind.Ubermutant && tiles <= 1 ? ScaleDamage( 10 ) : 0;
		internal int SearchRange => def.Range * 2;
		internal bool Engaged => State is Mode.Chase or Mode.Shoot or Mode.Pain;
		internal bool Reacting => reaction > 0;
		internal static int Hostility( float distance ) => Clamp( 80 - (int)(distance / 30), 1, 80 );
		internal bool Physical { get; private set; }

		// C.Suspend transfers actorat from the destination to the actual cell.
		internal void PhysicalPosition( int x, int y )
		{
			int cell = Cell( x >> 16, y >> 16 );
			if ( cell < 0 ) return;
			if ( w.occupied[Tile] == this ) w.occupied[Tile] = null;
			X = x; Y = y; Tile = cell;
			if ( !Ghost ) w.occupied[cell] ??= this;
			if ( Physical ) return;
			Physical = true;
			target = null; reaction = distance = 0; Dir = 8;
		}
		internal void ResumeGrid()
		{
			Physical = false;
			area = w.Area( Tile );
			Dir = 8; distance = reaction = 0;
			first = Engaged;
			Enter( first ? Mode.Chase : Mode.Stand );
		}
		// Physical combat dispatches after Advance has moved to the next animation row.
		internal int FiringPhase { get; private set; }
		internal int OrdinaryShots { get; private set; }
		internal bool OrdinaryTick( int tics, bool noticed, bool available )
		{
			if ( Spectre && State == Mode.Stand ) Advance( tics, true );
			if ( !Engaged )
			{
				if ( !available ) reaction = 0;
				else if ( reaction > 0 )
				{
					reaction -= tics;
					if ( reaction <= 0 ) Alert();
				}
				else if ( noticed ) { ambush = false; reaction = Reaction(); }
				return false;
			}
			OrdinaryShots = 0;
			return Advance( tics, true );
		}
		internal bool OrdinaryAttack( int tiles, float distance, int tics, float remaining = 0 )
		{
			if ( State != Mode.Chase ) return false;
			if ( Dog ? distance > 96 : w.Next() >= (Fake ? tics * 2 : Runner ? tics * 8 : tiles == 0 || tiles == 1 && remaining < 24 ? 300 : tics * 16 / tiles) ) return false;
			Enter( Mode.Shoot );
			return true;
		}
		void Fire()
		{
			if ( Dog ) w.Voice?.Invoke( this, AttackCue );
			if ( target == null ) return;
			if ( Payload is { } shot ) { w.Launch?.Invoke( this, target, shot ); if ( shot != Missile.HeavyRocket ) return; }
			int damage = 0, bonus = 0;
			if ( Dog )
			{
				damage = Bite( Abs( X - target.X ) <= 2 * F && Abs( Y - target.Y ) <= 2 * F );
			}
			else
			{
				if ( !w.Linked( area, target ) || !Visible( target ) ) return;
				w.Voice?.Invoke( this, AttackCue );
				int d = Range;
				damage = Bullet( d, target.Running );
				bonus = CloseBonus( d );
			}
			var victim = target;
			w.Attack?.Invoke( this, victim, ScaleDamage( damage ), false );
			if ( bonus > 0 ) w.Attack?.Invoke( this, victim, bonus, true );
		}

		bool Side( int i, bool open ) => !w.Wall( i ) && !ClassicMap.Solid( w.Map[i + 4096], w.Spear ) &&
			(w.occupied[i] == null || w.occupied[i] == this) && (open || !w.Portal( i ) || w.Doors[i] == 65535);
		bool Try( int d )
		{
			Dir = d;
			if ( d == 8 ) return false;
			if ( Free )
			{
				int sx = DX[d], sy = DY[d];
				return Probe( sx, sy ) && (sx == 0 || sy == 0 || Probe( sx, 0 ) && Probe( 0, sy ));
			}
			int x = Tile % 64, y = Tile / 64, u = x + DX[d], v = y + DY[d], i = Cell( u, v );
			bool diagonal = (d & 1) != 0;
			if ( !Side( i, !diagonal && !Dog && !Fake ) || diagonal && (!Side( Cell( u, y ), false ) || !Side( Cell( x, v ), false )) ) return false;
			if ( !Free && w.occupied[Tile] == this ) w.occupied[Tile] = null;
			Tile = i;
			if ( !Ghost ) w.occupied[i] = this;
			if ( w.Portal( i ) && w.Doors[i] != 65535 ) { w.Open?.Invoke( i ); distance = -1; }
			else { distance = F; area = w.Area( i ); }
			return true;
		}
		void Select( bool dodge, bool run = false ) =>
			SelectDirection( (target.X >> 16) - Tile % 64, (target.Y >> 16) - Tile / 64, dodge, run );

		internal void SelectDirection( int dx, int dy, bool dodge, bool run )
		{
			int old = Dir, reverse = old == 8 ? 8 : (old + 4) % 8;
			int x = dx > 0 ? 0 : 4, y = dy > 0 ? 6 : 2;
			if ( dodge )
			{
				if ( first ) { reverse = 8; first = false; }
				int diagonal = x == 0 ? (y == 6 ? 7 : 1) : (y == 6 ? 5 : 3);
				if ( (Abs( dx ) > Abs( dy )) != (w.Next() < 128) ) (x, y) = (y, x);
				if ( diagonal != reverse && Try( diagonal ) || x != reverse && Try( x ) || y != reverse && Try( y )
					|| (x ^ 4) != reverse && Try( x ^ 4 ) || (y ^ 4) != reverse && Try( y ^ 4 ) ) return;
			}
			else
			{
				if ( run ) { x = dx < 0 ? 0 : 4; y = dy < 0 ? 6 : 2; }
				else
				{
					if ( dx == 0 || x == reverse ) x = 8;
					if ( dy == 0 || y == reverse ) y = 8;
				}
				if ( Abs( dy ) > Abs( dx ) ) (x, y) = (y, x);
				if ( Try( x ) || Try( y ) || !run && Try( old ) ) return;
				bool ascending = w.Next() > 128;
				for ( int i = 2; i <= 4; i++ )
				{
					int d = ascending ? i : 6 - i;
					if ( (run || d != reverse) && Try( d ) ) return;
				}
			}
			if ( run || reverse == 8 || !Try( reverse ) ) Dir = 8;
		}
		void Choose( bool dodge )
		{
			if ( State == Mode.Chase ) { Select( dodge ); return; }
			int arrow = w.Map[Tile + 4096] - 90;
			if ( (uint)arrow < 8 ) Dir = arrow;
			distance = F;
			if ( !Try( Dir ) ) Dir = 8;
		}
		void Think( int tics )
		{
			bool dodge = false, run = false;
			if ( State is Mode.Stand or Mode.Path )
			{
				if ( reaction > 0 )
				{
					reaction -= tics;
					if ( reaction <= 0 && target != null ) { Alert(); return; }
				}
				else if ( (target = Find( true )) != null )
				{
					ambush = false;
					reaction = Reaction();
				}
				if ( State == Mode.Stand ) return;
			}
			else
			{
				target = Find( false ) ?? target ?? (Contact ? Find( false, true ) : null);
				if ( target == null ) return;
				run = Runner && Range < 4;
				dodge = !Contact && (Dog || Visible( target ));
				if ( !Dog && dodge )
				{
					int d = Range;
					int chance = Fake ? tics * 2 : Runner ? tics * 8 : d == 0 || d == 1 && distance < 16384 ? 300 : tics * 16 / d;
					if ( w.Next() < chance ) { Enter( Mode.Shoot ); return; }
				}
			}
			if ( Fake ) dodge = true;
			if ( Dir == 8 ) Choose( dodge );
			int move = tics * (State == Mode.Path ? (Dog ? 1500 : 512) : Speed);
			while ( move > 0 && Dir != 8 )
			{
				if ( Dog && State == Mode.Chase && Abs( target.X - X ) - move <= F && Abs( target.Y - Y ) - move <= F )
				{ Enter( Mode.Shoot ); return; }
				if ( distance < 0 )
				{
					w.Open?.Invoke( Tile );
					if ( w.Doors[Tile] != 65535 ) return;
					distance = F;
				}
				if ( move < distance )
				{
					int x = X + DX[Dir] * move, y = Y + DY[Dir] * move;
					foreach ( var p in w.Players )
						if ( w.Linked( area, p ) && Abs( x - p.X ) <= F && Abs( y - p.Y ) <= F )
						{
							if ( Contact && !w.IgnorePlayers ) w.Attack?.Invoke( this, p, ContactDamage( tics ), false );
							return;
						}
					X = x; Y = y; distance -= move;
					return;
				}
				X = Tile % 64 * F + F / 2; Y = Tile / 64 * F + F / 2;
				move -= distance;
				if ( run ) Select( false, true );
				else Choose( dodge );
			}
		}
		internal void Step( int tics )
		{
			if ( State == Mode.Dead ) return;
			if ( target != null && (w.IgnorePlayers || !w.Players.Contains( target )) ) target = null;
			if ( State is Mode.Shoot or Mode.Pain ) target = Find( false ) ?? target;
			Advance( tics, false );
			if ( (Contact && State == Mode.Chase) || State == Mode.Stand || State is Mode.Path or Mode.Chase && Phase is not (1 or 4) ) Think( tics );
			if ( Dir != 8 ) Facing = Dir;
		}
		bool Advance( int tics, bool ordinary )
		{
			bool fire = false;
			if ( Type == Kind.Angel && State == Mode.Die && Phase == 0 && Remaining == 10 && tics > 0 ) w.Voice?.Invoke( this, 18 );
			if ( Remaining != 0 )
			{
				Remaining -= tics;
				while ( Remaining <= 0 )
				{
					int carry = Remaining;
					if ( Armor && State == Mode.Chase && Phase is 0 or 3 && Free ) w.Voice?.Invoke( this, 31 );
					else if ( Armor && State == Mode.Chase && Phase is 0 or 3 )
						foreach ( var p in w.Players )
							if ( w.Linked( area, p ) ) { w.Voice?.Invoke( this, 31 ); break; }
					if ( State == Mode.Shoot && Program[Phase].Fire )
					{
						FiringPhase = Phase;
						if ( ordinary ) { OrdinaryShots++; fire = true; }
						else Fire();
					}
					// WL6 A_DeathScream draws its guard ordinal even with audio muted.
					if ( State == Mode.Die && Phase == 0 && !Boss )
					{
						int cue = SpearGrunt ? Type switch
						{
							Kind.SS => 16,
							Kind.Dog => 14,
							Kind.Mutant => 15,
							Kind.Officer => 20,
							_ => SpearScreams[w.Next() % 9]
						} : def.Death >= 0 ? def.Death : Screams[w.Next() % 8];
						w.Voice?.Invoke( this, cue );
					}
					// dos_boss_actions.AngelRows changes the cursor before following next.
					if ( Type == Kind.Angel && State == Mode.Shoot )
					{
						if ( Phase == 0 ) relaunches = 0;
						if ( Phase is 3 or 5 or 7 or 9 ) w.Voice?.Invoke( this, 144 );
						if ( Phase == 2 )
						{
							if ( ++relaunches == 3 ) { Phase = 4; Remaining = 80; continue; }
							if ( (w.Next() & 1) != 0 ) { State = Mode.Chase; Phase = 1; Remaining = 13; continue; }
							Phase = 1; Remaining = 20 + carry; continue;
						}
					}
					if ( Spectre && State == Mode.Die && Phase == 4 )
					{
						if ( !CanRevive() ) { Remaining = 10 + carry; continue; }
						Health = 1;
						if ( !Free ) w.occupied[Tile] = this;
						ambush = true;
						Dir = 8;
						distance = reaction = 0;
						Physical = false;
						State = Mode.Stand;
						Phase = 1;
						Remaining = 20;
						continue;
					}
					Phase++;
					if ( Spectre && State is Mode.Stand or Mode.Chase ) Phase %= 4;
					if ( State == Mode.Die && Phase == (Type switch
					{
						Kind.Spectre => -1,
						Kind.Angel or Kind.HitlerReal => 7,
						Kind.DeathKnight => 6,
						Kind.FakeHitler => 5,
						Kind.Ubermutant or Kind.Officer or Kind.Mutant => 4,
						_ => 3
					}) ) { Enter( Mode.Dead ); return false; }
					if ( State == Mode.Pain || State == Mode.Shoot && Phase == Program.Length ) Enter( Mode.Chase );
					else if ( Phase == (Ghost ? 2 : 6) && State is Mode.Path or Mode.Chase ) Phase = 0;
					Remaining = Duration + carry;
				}
			}
			return fire;
		}
	}
}
