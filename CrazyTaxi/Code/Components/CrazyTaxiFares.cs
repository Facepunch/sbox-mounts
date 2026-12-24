using CrazyTaxi.Formats;
using CrazyTaxi.Resource;

namespace CrazyTaxi;

/// <summary>
/// The people waiting for a taxi. The game's coins over them and rings round them are left out. As in the game they stand
/// about from 1100 units (the Original: 700) or as far as the map is shown, look out within 750, wave within 500, and turn to the taxi; here the viewer
/// is the taxi. Nobody gets in: that's the game's, not the map's. Everyone sees their own.
/// </summary>
public sealed class CrazyTaxiFares : Component, Component.ExecuteInEditor
{
	[Property] public int Stage { get; set; }
	[Property] public int Challenge { get; set; } = -1;
	/// <summary>Says how far off they are there.</summary>
	[Property] public CrazyTaxiSight Sight { get; set; }

	const float TickLength = 1 / 60f;
	/// <summary>Where they change what they do (0x01354DD4 on), and where they're one flat model (0x01354954).</summary>
	const float Idle = 1000, Looks = 750, Hails = 500, Close = 150, Flat = 500;
	/// <summary>How long it takes to go over into what they do close by (0x0059FAA4).</summary>
	const int Blend = 15;

	sealed class Person
	{
		public int Index, Doing = -1, Frame, Blending;
		public bool Wants;
		public Vector3 At, Up;
		public float Yaw;
		public Transform[][] Movement;
		public Transform[] Before;
		public FigureObject Figure;
	}

	CrazyTaxiMount _mount;
	GameExe _exe;
	List<Fares.Fare> _fares;
	Figures _figures;
	Ground _ground;
	readonly Dictionary<uint, Transform[][]> _movements = new();
	readonly Dictionary<int, Person> _people = new();
	uint _random = 1;
	int _ticks;
	float _owed;
	Transform? _editor;

	/// <summary>How many there are now.</summary>
	public int Count => _people.Count;

	protected override void DrawGizmos()
	{
		if ( Scene.IsEditor ) _editor = new Transform( Gizmo.Camera.Position, Gizmo.Camera.Rotation );
	}

	protected override void OnDisabled()
	{
		foreach ( var person in _people.Values ) person.Figure.Delete();
		_people.Clear();
		_fares = null;
	}

	bool Load()
	{
		if ( _fares is not null ) return true;
		_mount = CrazyTaxiMount.Current;
		if ( _mount is null ) return false;
		// Its own: the mount lets go of it when it's indexed again
		_exe = _mount.Exe;
		_figures = new Figures( _exe, _mount.MotionFile() );
		_ground = new Ground( _mount.Exe, _mount.ColFile( Stage ), Challenge );
		_movements.Clear();
		_fares = Fares.Read( _mount.Exe, Stage, Challenge );
		return true;
	}

	protected override void OnUpdate()
	{
		if ( (Scene.IsEditor ? _editor : Scene.Camera?.WorldTransform) is not { } eye || !Load() ) return;
		var from = Conv.Game( eye.Position );
		_owed = MathF.Min( _owed + Time.Delta, 4 * TickLength );
		if ( _owed < TickLength ) return;
		for ( ; _owed >= TickLength; _owed -= TickLength ) Tick( from );
		foreach ( var person in _people.Values ) Show( person, from );
	}

	/// <summary>The game's generator (0x0134EBC0): fifteen bits.</summary>
	int Random()
	{
		_random = _random * 0x41C64E6D + 0x3039;
		return (int)(_random >> 16 & 0x7FFF);
	}

	/// <summary>Crazy Box's 3-1, where half of them wait for the other half.</summary>
	bool Friends => Stage == 3 && Challenge == 8;

	void Tick( Vector3 from )
	{
		// They come within these and go past those (FUN_004FC3A0)
		float near = Stage == 2 ? 700 : Friends ? 1500 : 1100, gone = Stage == 2 ? 750 : Friends ? 1600 : 1200;
		(near, gone) = (CrazyTaxiSight.Reach( Sight, near ), CrazyTaxiSight.Reach( Sight, gone - 100 ) + 100);
		for ( int i = 0; i < _fares.Count; i++ )
		{
			float far = _fares[i].At.Distance( from );
			if ( _people.TryGetValue( i, out var person ) )
			{
				if ( far <= gone ) { Move( person, far, from ); continue; }
				person.Figure.Delete();
				_people.Remove( i );
			}
			else if ( far < near ) _people[i] = Create( i );
		}
		_ticks++;
	}

	Person Create( int index )
	{
		var fare = _fares[index];
		// Where they want to go changes every ten seconds, for those who aren't there yet
		int choice = _ticks / 600 % 3;
		var ground = _ground.Under( fare.At );
		var person = new Person
		{
			Index = index,
			Up = ground.Surface == -1 ? Vector3.Up : ground.Up,
			At = ground.Surface == -1 ? fare.At : fare.At.WithY( ground.Height ),
			Wants = fare.To[choice] != -1,
		};
		person.Figure = new FigureObject( Scene.SceneWorld, _mount, Stage, _figures.Parts( fare.Figure ), Fares.Flat( _exe, fare.Figure ) );
		return person;
	}

	void Move( Person person, float far, Vector3 from )
	{
		var fare = _fares[person.Index];
		int doing = far < Close ? 3 : far < Hails ? 2 : far < Looks ? 1 : far >= Idle || person.Doing < 0 ? 0 : person.Doing;
		if ( doing != person.Doing )
		{
			var choices = Fares.Movements( fare.Figure, person.Wants, Friends && !Fares.Waits( fare.Figure ) ? 3 : doing );
			person.Before = doing == 3 && person.Movement is not null ? person.Movement[person.Frame] : null;
			person.Blending = 0;
			person.Movement = Frames( choices[Random() % choices.Length] );
			person.Frame = 0;
			if ( doing == 2 && person.Doing < 2 && person.Wants && !(Friends && !Fares.Waits( fare.Figure )) ) Shout( person, fare.Figure );
			person.Doing = doing;
		}
		else if ( person.Before is null ) person.Frame = (person.Frame + 1) % person.Movement.Length;
		else if ( ++person.Blending >= Blend ) person.Before = null;

		if ( far <= Flat )
		{
			// A twentieth of the way round to the taxi each tick (FUN_004B1180), or to the friend (FUN_004B0FD0)
			var to = (Friends && !Fares.Waits( fare.Figure ) ? _fares[fare.To[0]].At : from) - person.At;
			float target = MathF.Atan2( to.x, to.z ), turn = person.Yaw - target;
			turn -= MathF.Round( turn / (2 * MathF.PI) ) * 2 * MathF.PI;
			person.Yaw = target + turn * 0.95f;
		}
	}

	/// <summary>Whose voice each figure has, from 0x17 on (FUN_004B5FF0).</summary>
	static ReadOnlySpan<byte> Voices => [3, 1, 2, 0, 2, 2, 2, 4, 0, 1, 1, 2, 1, 1, 3, 0, 2, 3, 1, 1, 3, 1, 3, 0, 3, 1, 1, 3, 0, 1, 3, 2, 0, 3, 1, 1];

	/// <summary>They call the taxi once as it comes near enough to wave at (FUN_004B0550, FUN_004C8430): five voices, 0x01355418.</summary>
	void Shout( Person person, int figure )
	{
		if ( figure - 0x17 is >= 0 and var i && i < Voices.Length ) Effects.Play( Scene, Voices[i] * 0x10000u + 0xDA9, Conv.Position( person.At + new Vector3( 0, 16, 0 ) ) );
	}

	Transform[][] Frames( uint movement )
	{
		if ( _movements.TryGetValue( movement, out var frames ) ) return frames;
		return _movements[movement] = FigureObject.Engine( _figures.Frames( movement ) );
	}

	void Show( Person person, Vector3 from )
	{
		float far = person.At.Distance( from );
		if ( person.Movement is null ) return;
		if ( far > Flat ) person.Figure.ShowFlat( person.At, from );
		else
		{
			var pose = person.Movement[person.Frame];
			if ( person.Before is { } before )
			{
				float t = person.Blending / (float)Blend;
				pose = pose.Select( ( p, i ) => new Transform( Vector3.Lerp( before[i].Position, p.Position, t ), Rotation.Slerp( before[i].Rotation, p.Rotation, t ) ) ).ToArray();
			}
			person.Figure.Show( new Transform( Conv.Position( person.At ), Conv.ObjectRotation( (int)(person.Yaw * FigureObject.Units) + 0x8000, 0 ) ), pose, person.Up );
		}
	}
}
