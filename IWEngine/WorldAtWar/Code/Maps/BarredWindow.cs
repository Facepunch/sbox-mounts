namespace WorldAtWar;

/// <summary>
/// The boards of a window. Everyone moves their own, and the host says which ones are there. Zombies tear them off, and
/// players put them back for a few points.
/// </summary>
[Hide]
public sealed class BarredWindow : Component, IShop
{
	const float BehindFar = 200, BehindWide = 110, Floor = 70, HoleWide = 60;
	/// <summary>How far from the boards zombies stand, and how far from each other.</summary>
	const float StandBack = 36, SideBySide = 28;
	/// <summary>How close to a zombie someone has to be to get clawed through the window.</summary>
	const float ClawReach = 72;
	/// <summary>How long a board flies when it's off, and how long it takes to float back.</summary>
	const float FallTime = 1.2f, FloatTime = 0.7f, SlamTime = 0.12f, Gravity = 500, FloatBack = 34;

	/// <summary>What the game's animations call the places where three of them can stand.</summary>
	internal static string[] SpotNames => ["m", "r", "l"];
	internal const int SpotCount = 3;

	internal WindowPlan Plan { get; set; }
	/// <summary>One for each board.</summary>
	internal GameObject[] Parts { get; set; } = [];

	int _shown = -1;
	bool _checked;
	float[] _times = [];
	(Vector3 Way, Angles Turn)[] _throws = [];

	static SoundLibrary Sounds => (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.Sounds;
	static ZombiesMode Mode => ZombiesMode.Current;

	internal Transform Frame => Plan.Frame;
	internal int Whole => (1 << Plan.Boards.Length) - 1;
	int Boards => Plan is null ? 0 : (Mode?.BoardsOf( Plan.Id ) ?? Whole) & Whole;
	internal bool HasBoard( int board ) => board >= 0 && (Boards & 1 << board) != 0;
	internal bool IsOpen => Boards == 0;
	internal bool IsWhole => Boards == Whole;
	bool IsBusy => Scene.GetAllComponents<WarZombie>().Any( x => x.IsCrossing && IsBehind( x.WorldPosition ) );

	internal Vector3 PlaceOf( int spot ) => Frame.PointToWorld( new Vector3( Plan.Wall - StandBack, spot switch { 1 => -SideBySide, 2 => SideBySide, _ => 0 }, 0 ) );

	/// <summary>Whether a jump from one place to another leads in through it.</summary>
	internal bool Crosses( Vector3 from, Vector3 to )
	{
		var (a, b) = (Frame.PointToLocal( from ), Frame.PointToLocal( to ));
		if ( Plan is null || !IsBehind( from ) || a.x >= Plan.Wall || b.x < Plan.Wall ) return false;
		var at = Vector3.Lerp( a, b, (Plan.Wall - a.x) / (b.x - a.x) );
		return MathF.Abs( at.y ) < HoleWide && MathF.Abs( at.z ) < Floor * 1.5f;
	}

	bool IsBehind( Vector3 place ) => Plan is not null && Frame.PointToLocal( place ) is var at && at.x > -BehindFar && at.x < Plan.Wall + 5 && MathF.Abs( at.y ) < BehindWide && MathF.Abs( at.z ) < Floor;

	/// <summary>Whether something is on the side that zombies come from.</summary>
	internal bool IsNearOutside( Vector3 place ) => IsBehind( place );

	/// <summary>The nearest place in front of it that nobody else has.</summary>
	internal int? FindSpot( WarZombie zombie )
	{
		var others = Scene.GetAllComponents<WarZombie>().Where( x => x != zombie ).ToArray();
		var free = Enumerable.Range( 0, SpotCount ).Where( x => !others.Any( y => y.Holds( this, x ) ) ).OrderBy( x => PlaceOf( x ).Distance( zombie.WorldPosition ) ).ToArray();
		return free.Length > 0 ? free[0] : null;
	}

	/// <summary>The board that's closest to someone and that nobody pulls at yet.</summary>
	internal int? FindBoard( Vector3 from )
	{
		var zombies = Scene.GetAllComponents<WarZombie>().ToArray();
		var free = Enumerable.Range( 0, Plan.Boards.Length ).Where( x => HasBoard( x ) && !zombies.Any( y => y.Pulls( this, x ) ) ).OrderBy( x => Plan.Boards[x].At.Position.Distance( from + Vector3.Up * 45 ) ).ToArray();
		return free.Length > 0 ? free[0] : null;
	}

	/// <summary>Someone who stands too close to the window.</summary>
	internal GameObject PreyOf( Vector3 zombie ) => !Plan.Reaches ? null : ZombiesMode.Alive( Scene ).FirstOrDefault( x => !ZombiesMode.IsDown( x ) && (x.WorldPosition - zombie).WithZ( 0 ).Length <= ClawReach && MathF.Abs( x.WorldPosition.z - zombie.z ) < Floor )?.GameObject;

	string IShop.Id => Plan?.Id;
	IEnumerable<Vector3> IShop.Counters => Plan is null || IsWhole ? [] : [Plan.Counter];
	string IShop.Verb => "to";
	string IShop.Press => "Hold ";
	(string Title, int Cost, string Problem)? IShop.Offer( PlayerController player ) => Plan is null || IsWhole || IsBusy ? null : ("rebuild barrier", 0, null);
	bool IShop.Sell( PlayerController player ) => Mode?.Rebuild( player, this ) == true;

	protected override void OnUpdate()
	{
		if ( Plan is null || Parts.Length == 0 ) return;
		if ( _times.Length != Parts.Length ) (_times, _throws, _shown) = (Enumerable.Repeat( 100f, Parts.Length ).ToArray(), new (Vector3, Angles)[Parts.Length], Whole);
		int boards = Boards;
		for ( int i = 0; i < Parts.Length; i++ )
		{
			if ( !Parts[i].IsValid() ) continue;
			bool on = (boards & 1 << i) != 0;
			if ( on != ((_shown & 1 << i) != 0) )
			{
				// It was like this before we got here
				_times[i] = _checked ? 0 : 100;
				if ( _checked ) Begin( i, on );
			}
			else if ( _times[i] > 10 && _checked ) continue;
			float before = _times[i];
			_times[i] += Time.Delta;
			if ( on ) FloatIn( i, before );
			else Fall( i );
		}
		_shown = boards;
		_checked = true;
	}

	void Begin( int board, bool on )
	{
		var sounds = Sounds;
		var at = Plan.Boards[board].At.Position;
		sounds?.PlayAt( on ? "repair_boards" : "break_boards", at );
		if ( on ) sounds?.PlayAt( "boards_float", at );
		// Whoever tore it off throws it behind them
		else _throws[board] = (Frame.Rotation * new Vector3( Game.Random.Float( -120, -60 ), Game.Random.Float( -50, 50 ), Game.Random.Float( 60, 130 ) ), new Angles( Game.Random.Float( -300, 300 ), Game.Random.Float( -200, 200 ), Game.Random.Float( -300, 300 ) ));
	}

	void Fall( int board )
	{
		float time = _times[board];
		var (part, plan) = (Parts[board], Plan.Boards[board]);
		part.Enabled = time < FallTime;
		if ( !part.Enabled ) return;
		var place = plan.At.Position + _throws[board].Way * time - Vector3.Up * Gravity / 2 * time * time;
		// The ground outside isn't always as high as at the window, but it's close
		bool lies = place.z < Frame.Position.z + 2;
		part.WorldPosition = lies ? place.WithZ( Frame.Position.z + 2 ) : place;
		if ( !lies ) part.WorldRotation = (_throws[board].Turn * time).ToRotation() * plan.At.Rotation;
	}

	/// <summary>Boards go back up by themselves, wait a moment in front of the hole, and slam into place.</summary>
	void FloatIn( int board, float before )
	{
		float time = _times[board];
		var (part, plan) = (Parts[board], Plan.Boards[board]);
		part.Enabled = true;
		var ready = plan.At.Position + Frame.Rotation.Forward * FloatBack;
		var from = ready.WithZ( Frame.Position.z + 4 );
		float up = Math.Clamp( time / FloatTime, 0, 1 ), slam = Math.Clamp( (time - FloatTime) / SlamTime, 0, 1 );
		part.WorldPosition = Vector3.Lerp( Vector3.Lerp( from, ready, up * up * (3 - 2 * up) ), plan.At.Position, slam );
		part.WorldRotation = Rotation.FromYaw( (1 - up) * 90 ) * plan.At.Rotation;
		if ( before < FloatTime + SlamTime && time >= FloatTime + SlamTime ) Sounds?.PlayAt( "board_slam", plan.At.Position );
	}
}
