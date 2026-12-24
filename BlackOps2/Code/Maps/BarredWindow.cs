namespace BlackOps2;

/// <summary>A window with boards in front of it.</summary>
/// <param name="Frame">What the animations go by: on the floor below the window, this much higher, with its front to the inside.</param>
/// <param name="Counter">Where to stand to put boards back.</param>
sealed record WindowPlan( string Id, Transform Frame, Vector3 Counter, string[] Boards );

/// <summary>How a board comes off and goes back on, frame by frame and as seen from the window.</summary>
sealed record BoardMoves( Transform[] Off, Transform[] On, float FrameRate );

/// <summary>
/// The boards of a window. Everyone moves their own, and the host says which ones are there. Zombies tear them off, and
/// players put them back for a few points.
/// </summary>
[Hide]
public sealed class BarredWindow : Component, IShop
{
	/// <summary>How far above the floor the animations have their middle, and how far inside the wall is.</summary>
	internal const float FrameHeight = 31, Wall = 33;
	const float BehindFar = 170, BehindWide = 95, Floor = 60, HoleWide = 48;
	/// <summary>How close to the window someone has to be to get clawed.</summary>
	const float ClawNear = 15, ClawFar = 92, ClawWide = 52;
	/// <summary>Zombies don't climb in all at once.</summary>
	const float ClimbGap = 0.8f;
	const float SlamAt = 0.93f;

	/// <summary>Where three of them can stand, and what the game calls that.</summary>
	internal static Vector3[] Spots => [new( -22.6f, -0.8f, -FrameHeight ), new( -20.5f, 30, -FrameHeight ), new( -19.8f, -33, -FrameHeight )];
	internal static string[] SpotNames => ["m", "l", "r"];

	internal WindowPlan Plan { get; set; }
	internal BoardMoves[] Moves { get; set; } = [];
	/// <summary>One for each board.</summary>
	internal GameObject[] Parts { get; set; } = [];

	int _shown = ZombiesMode.AllBoards;
	bool _checked;
	float[] _times = [];
	bool[] _slammed = [];
	TimeSince _sinceClimb;

	internal Transform Frame => Plan.Frame;
	internal Vector3 At( Vector3 place ) => Plan.Frame.PointToWorld( place );
	internal Vector3 PlaceOf( int spot ) => At( Spots[spot] );
	static SoundLibrary Sounds => (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.Sounds;
	static ZombiesMode Mode => ZombiesMode.Current;

	int Boards => Plan is not null && Mode is { } mode ? mode.BoardsOf( Plan.Id ) : ZombiesMode.AllBoards;
	internal bool HasBoard( int board ) => board >= 0 && (Boards & 1 << board) != 0;
	internal bool IsOpen => Boards == 0;
	internal bool IsWhole => Boards == ZombiesMode.AllBoards;
	internal bool IsBusy => Scene.GetAllComponents<Zombie>().Any( x => x.IsClimbingIn( this ) );

	/// <summary>The window that someone has to go through next to get somewhere, or null.</summary>
	internal static BarredWindow OnWay( Scene scene, Vector3 from, Vector3 to )
	{
		var near = scene.GetAllComponents<BarredWindow>().Where( x => x.IsBehind( from ) ).ToArray();
		if ( near.Length == 0 || scene.NavMesh.CalculatePath( new Sandbox.Navigation.CalculatePathRequest { Start = from, Target = to } ) is not { IsValid: true } path ) return null;
		for ( int i = 1; i < path.Points.Count; i++ )
			if ( near.FirstOrDefault( x => x.IsCrossed( path.Points[i - 1].Position, path.Points[i].Position ) ) is { } window ) return window;
		return null;
	}

	/// <summary>Whether a jump from one place to another leads in through it.</summary>
	internal bool Crosses( Vector3 from, Vector3 to ) => IsBehind( from ) && IsCrossed( from, to );

	bool IsBehind( Vector3 place ) => Plan is not null && Frame.PointToLocal( place ) is var at && at.x is > -BehindFar and < Wall - 5 && MathF.Abs( at.y ) < BehindWide && MathF.Abs( at.z + FrameHeight ) < Floor;

	bool IsCrossed( Vector3 from, Vector3 to )
	{
		var (a, b) = (Frame.PointToLocal( from ), Frame.PointToLocal( to ));
		if ( a.x >= Wall || b.x < Wall ) return false;
		var at = Vector3.Lerp( a, b, (Wall - a.x) / (b.x - a.x) );
		return MathF.Abs( at.y ) < HoleWide && MathF.Abs( at.z + FrameHeight ) < Floor * 1.5f;
	}

	/// <summary>The nearest place in front of it that nobody else has.</summary>
	internal int? FindSpot( Zombie zombie )
	{
		var others = Scene.GetAllComponents<Zombie>().Where( x => x != zombie ).ToArray();
		var free = Enumerable.Range( 0, Spots.Length ).Where( x => !others.Any( y => y.Holds( this, x ) ) ).OrderBy( x => PlaceOf( x ).Distance( zombie.WorldPosition ) ).ToArray();
		return free.Length > 0 ? free[0] : null;
	}

	/// <summary>A board that nobody pulls at yet.</summary>
	internal int? FindBoard()
	{
		var zombies = Scene.GetAllComponents<Zombie>().ToArray();
		var free = Enumerable.Range( 0, ZombiesMode.BoardCount ).Where( x => HasBoard( x ) && !zombies.Any( y => y.Pulls( this, x ) ) ).ToArray();
		return free.Length > 0 ? Game.Random.FromArray( free ) : null;
	}

	/// <summary>Whether it's someone's turn to climb in.</summary>
	internal bool LetIn()
	{
		if ( _sinceClimb < ClimbGap ) return false;
		_sinceClimb = 0;
		return true;
	}

	/// <summary>Someone who stands too close to the window.</summary>
	internal GameObject PreyInReach() => ZombiesMode.Alive( Scene ).FirstOrDefault( x => !ZombiesMode.IsDown( x ) && !ZombiesMode.IsHidden( x.GameObject ) && Frame.PointToLocal( x.WorldPosition ) is var at
		&& at.x is > ClawNear and < ClawFar && MathF.Abs( at.y ) < ClawWide && MathF.Abs( at.z + FrameHeight ) < Floor )?.GameObject;

	IEnumerable<Vector3> IShop.Counters => Plan is null || IsWhole ? [] : [At( new Vector3( Wall, 0, -FrameHeight ) )];
	string IShop.Verb => "to";
	string IShop.Press => "Hold ";
	(string Title, int Cost, string Problem)? IShop.Offer( PlayerController player ) => Plan is null || IsWhole || IsBusy || ZombiesMode.IsDown( player ) || ZombiesMode.IsDrinking( player ) ? null : ("rebuild the barrier", 0, null);
	// That goes on for as long as the key is held
	void IShop.Buy( PlayerController player ) { }

	// Maps are built while another clock runs
	protected override void OnStart() => _sinceClimb = 10;

	protected override void OnUpdate()
	{
		if ( Plan is null || Parts.Length == 0 ) return;
		if ( _times.Length != Parts.Length ) (_times, _slammed) = (Enumerable.Repeat( 100f, Parts.Length ).ToArray(), Enumerable.Repeat( true, Parts.Length ).ToArray());
		int boards = Boards;
		for ( int i = 0; i < Parts.Length; i++ )
		{
			if ( !Parts[i].IsValid() ) continue;
			bool on = (boards & 1 << i) != 0;
			if ( on != ((_shown & 1 << i) != 0) )
			{
				// It was like this before we got here
				_times[i] = _checked ? 0 : 100;
				_slammed[i] = !_checked || !on;
				if ( _checked ) Sounds?.PlayAt( on ? "zmb_repair_boards" : "zmb_break_boards", Parts[i].WorldPosition );
			}
			var moves = on ? Moves[i].On : Moves[i].Off;
			float length = (moves.Length - 1) / Moves[i].FrameRate;
			if ( _times[i] > length + 1 && _checked && on == ((_shown & 1 << i) != 0) ) continue;
			_times[i] += Time.Delta;
			float frame = MathF.Min( _times[i] * Moves[i].FrameRate, moves.Length - 1 );
			int first = Math.Min( (int)frame, moves.Length - 2 );
			Parts[i].WorldTransform = Frame.ToWorld( global::Transform.Lerp( moves[first], moves[first + 1], frame - first, true ) );
			if ( _slammed[i] || _times[i] < length * SlamAt ) continue;
			_slammed[i] = true;
			Sounds?.PlayAt( "zmb_board_slam", Parts[i].WorldPosition );
		}
		_shown = boards;
		_checked = true;
	}
}
