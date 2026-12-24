using CrazyTaxi.Formats;
using CrazyTaxi.Resource;

namespace CrazyTaxi;

/// <summary>
/// The figures with a place of their own: in the Arcade the two officers at the police station (FUN_004E5A10), two pairs playing
/// tennis (FUN_004AE120) and three divers in the bay (FUN_004AE580); in Crazy Box's 3-3 the two who watch (FUN_004E28E0).
/// </summary>
public sealed class CrazyTaxiFigures : Component, Component.ExecuteInEditor
{
	[Property] public int Stage { get; set; }
	/// <summary>Says how far off they are there.</summary>
	[Property] public CrazyTaxiSight Sight { get; set; }
	[Property] public int Challenge { get; set; } = -1;

	/// <summary>Whether a stage has any.</summary>
	public static bool Any( int stage, int challenge ) => stage == 1 || stage == 3 && challenge == 10;

	const float TickLength = 1 / 60f;
	const uint Swimming = 0x0C9F0978;

	sealed class Actor
	{
		public FigureObject Figure;
		public Vector3 At, Home;
		public float Range, Yaw;
		/// <summary>Turned to the viewer.</summary>
		public bool Watches;
		/// <summary>A keyed movement, or one after another frame by frame.</summary>
		public uint Keyed;
		public Transform[][][] Frames;
		/// <summary>A diver's: how fast, how steep, where it's turning to, how long yet, and what it's doing.</summary>
		public bool Dives;
		public float Speed, Pitch, Target, Time;
		public int Left, Doing;
	}

	List<Actor> _actors;
	Figures _figures;
	Ground _ground;
	uint _random = 1;
	int _ticks;
	float _owed;
	Transform? _editor;

	protected override void DrawGizmos()
	{
		if ( Scene.IsEditor ) _editor = new Transform( Gizmo.Camera.Position, Gizmo.Camera.Rotation );
	}

	protected override void OnDisabled()
	{
		foreach ( var actor in _actors ?? [] ) actor.Figure.Delete();
		_actors = null;
	}

	bool Load()
	{
		if ( _actors is not null ) return true;
		if ( CrazyTaxiMount.Current is not { } mount ) return false;
		var exe = mount.Exe;
		_figures = new Figures( exe, mount.MotionFile() );
		_actors = new();
		FigureObject Make( int figure ) => new( Scene.SceneWorld, mount, Stage, _figures.Parts( figure ), blob: false );

		if ( Stage == 3 )
		{
			_actors.Add( new Actor { Figure = Make( 0x16 ), At = exe.ReadVector( 0x013A33D4 ) + new Vector3( 0, 0, exe.ReadF32( 0x0056C09C ) ), Range = 1500, Watches = true, Frames = [FigureObject.Engine( _figures.Frames( 0x0CADBCA8 ) )] } );
			_actors.Add( new Actor { Figure = Make( 0x24 ), At = exe.ReadVector( 0x013A3974 ), Range = 1500, Watches = true, Keyed = 0x0C9EF530 } );
			return true;
		}

		var place = exe.ReadVector( 0x0056E0FC );
		_actors.Add( new Actor
		{
			Figure = Make( 0xE ),
			Range = 1500,
			Keyed = 0x0C9EFE54,
			Yaw = MathF.PI,
			At = place + new Vector3( exe.ReadF32( 0x0056E364 ), exe.ReadF32( 0x005A0990 ), exe.ReadF32( 0x005A0A8C ) )
		} );
		_actors.Add( new Actor
		{
			Figure = Make( 0xF ),
			Range = 1500,
			Keyed = 0x0C9F173C,
			Yaw = MathF.PI / 2,
			At = new Vector3( exe.ReadF32( 0x0056E1E4 ) + exe.ReadF32( 0x005A0A84 ), place.y, exe.ReadF32( 0x0056E1EC ) + exe.ReadF32( 0x005A0A88 ) )
		} );

		// Each pair: both places, both headings; and the four strokes of a rally, a movement for each of the two
		for ( uint pair = 0; pair < 2; pair++ )
			for ( uint one = 0; one < 2; one++ )
				_actors.Add( new Actor
				{
					Figure = Make( 0x10 ),
					Range = 750,
					At = exe.ReadVector( 0x005699F4 + 24 * pair + 12 * one ),
					Yaw = exe.ReadU32( 0x01352A9C + 8 * pair + 4 * one ) / FigureObject.Units,
					Frames = Enumerable.Range( 0, 4 ).Select( k => FigureObject.Engine( _figures.Frames( exe.ReadU32( 0x01352A7C + 8 * (uint)k + 4 * one ) ) ) ).ToArray()
				} );

		_ground = new Ground( mount.Exe, mount.ColFile( Stage ) );
		for ( uint k = 0; k < 3; k++ )
		{
			var home = exe.ReadVector( 0x00569A24 + 12 * k );
			_actors.Add( new Actor { Figure = Make( 0x15 ), At = home, Home = home, Dives = true, Left = 240 } );
		}
		return true;
	}

	protected override void OnUpdate()
	{
		if ( (Scene.IsEditor ? _editor : Scene.Camera?.WorldTransform) is not { } eye || !Load() ) return;
		var from = Conv.Game( eye.Position );
		_owed = MathF.Min( _owed + Time.Delta, 4 * TickLength );
		if ( _owed < TickLength ) return;
		// Only seen from under water, as the game has it (0x005A0114)
		bool under = from.y < -1237;
		for ( ; _owed >= TickLength; _owed -= TickLength )
		{
			_ticks++;
			if ( under ) foreach ( var actor in _actors ) if ( actor.Dives ) Dive( actor );
		}
		foreach ( var actor in _actors )
		{
			if ( actor.Dives ? !under : actor.At.Distance( from ) >= CrazyTaxiSight.Reach( Sight, actor.Range ) ) { actor.Figure.Hide(); continue; }
			if ( actor.Watches ) actor.Yaw = MathF.Atan2( from.x - actor.At.x, from.z - actor.At.z ) + MathF.PI;
			Transform[] pose;
			if ( actor.Frames is { } frames )
			{
				var movement = frames[_ticks / 60 % frames.Length];
				pose = movement[_ticks % 60 % movement.Length];
			}
			else pose = FigureObject.Engine( _figures.Keyed( actor.Dives ? Swimming : actor.Keyed, actor.Dives ? actor.Time : actor.Watches ? 0 : _ticks % 10000 ) );
			actor.Figure.Show( new Transform( Conv.Position( actor.At ), Conv.ObjectRotation( (int)(actor.Yaw * FigureObject.Units), (int)(actor.Pitch * FigureObject.Units) ) ), pose, Vector3.Up );
		}
	}

	/// <summary>The game's generator (0x0134EBC0): fifteen bits.</summary>
	int Random()
	{
		_random = _random * 0x41C64E6D + 0x3039;
		return (int)(_random >> 16 & 0x7FFF);
	}

	/// <summary>A tick of a diver: floating, swimming about, or down and up again (FUN_004AD110, FUN_004ADB10).</summary>
	void Dive( Actor a )
	{
		const float Turn = 1 / FigureObject.Units;
		static float Ease( float value, float to, float keep ) => to + (value - to) * keep;
		switch ( a.Doing )
		{
			case 0:
				a.Speed = a.Speed < 0.01f ? 0.01f : a.Speed * 0.9f;
				a.Pitch = Ease( a.Pitch, 0x10 * Turn, 0.99f );
				a.Left = 240;
				if ( _ticks % 120 == 0 ) a.Doing = Random() % 3;
				break;
			case 1:
				if ( _ticks % 45 == 1 ) a.Target = a.Yaw + (Random() % 5 - 1) * 1274 * Turn;
				a.Yaw = Ease( a.Yaw, a.Target, 0.95f );
				a.Pitch = Ease( a.Pitch, -0xB6 * Turn, 0.95f );
				if ( a.Speed < 0.1f ) a.Speed += 0.01f;
				if ( --a.Left < -240 ) a.Doing = 0;
				break;
			default:
				if ( a.Left >= 0 )
				{
					a.Pitch = Ease( a.Pitch, -0x238E * Turn, 0.99f );
					a.Left--;
					if ( a.Speed < 0.2f ) a.Speed += 0.01f;
					break;
				}
				a.Pitch = Ease( a.Pitch, 0x31C7 * Turn, 0.99f );
				if ( a.Speed < 0.4f ) a.Speed += 0.01f;
				if ( a.At.y >= a.Home.y - 0.5f ) a.Doing = 0;
				break;
		}

		// Along its -Z, and round again at the edges of its hundred units
		var (sin, cos) = MathF.SinCos( a.Pitch );
		var at = a.At + new Vector3( -cos * MathF.Sin( a.Yaw ), sin, -cos * MathF.Cos( a.Yaw ) ) * a.Speed;
		static float Wrap( float value, float home ) => value - home > 50 ? home + 50 : value - home < -50 ? home - 50 : value;
		at = new Vector3( Wrap( at.x, a.Home.x ), at.y, Wrap( at.z, a.Home.z ) );
		var ground = _ground.Under( at );
		if ( ground.Surface != -1 ) at.y = MathF.Max( at.y, ground.Height - 2.5f );
		at.y = MathF.Min( at.y, a.Home.y );
		a.At = at;
		a.Time += a.Speed * 10;
		if ( a.Time >= 49 ) a.Time -= 49;
	}
}
