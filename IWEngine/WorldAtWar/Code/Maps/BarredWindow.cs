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
	/// <summary>
	/// The game's own times. A board gets thrown out, away from the players. It comes back from where it landed: up
	/// to the height it belongs at while it turns, and after a moment into place.
	/// </summary>
	const float ThrowFar = 100, ThrowMore = 100, ThrowSpeed = 200, ThrowFaster = 100, Gravity = 800, Drop = 200;
	const float RiseTime = 0.15f, TurnTime = 0.3f, HangTime = 0.2f, SlamTime = 0.1f;
	/// <summary>How much of all that is left with Speed Cola.</summary>
	const float QuickTurn = 0.15f, QuickHang = 0.1f, QuickSlam = 0.05f;
	const float OftenFlat = 0.6f;
	const string Splinters = "impacts/large_woodhit";

	/// <summary>What the game's animations call the places where three of them can stand.</summary>
	internal static string[] SpotNames => ["m", "r", "l"];
	internal const int SpotCount = 3;

	internal WindowPlan Plan { get; set; }
	/// <summary>One for each board.</summary>
	internal GameObject[] Parts { get; set; } = [];

	int _shown = -1;
	bool _checked;
	float[] _times = [];
	Throw[] _throws = [];

	/// <param name="Way">How fast it starts.</param>
	/// <param name="Lands">Where it comes down, after Time.</param>
	readonly record struct Throw( Vector3 Way, Vector3 Lands, float Time, float Pitch );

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
		if ( _times.Length != Parts.Length ) (_times, _throws, _shown) = (Enumerable.Repeat( 100f, Parts.Length ).ToArray(), Enumerable.Range( 0, Parts.Length ).Select( PlanThrow ).ToArray(), Whole);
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
		if ( on )
		{
			sounds?.PlayAt( "boards_float", at );
			return;
		}
		_throws[board] = PlanThrow( board );
		EffectSystem.Play( Scene, Splinters, at );
	}

	/// <summary>Whoever tears it off throws it behind them.</summary>
	Throw PlanThrow( int board )
	{
		var from = Plan.Boards[board].At.Position;
		var to = from + Frame.Rotation.Backward * (ThrowFar + Game.Random.Float( ThrowMore ));
		var ground = Scene.Trace.Ray( to + Vector3.Up * 16, to - Vector3.Up * Drop ).IgnoreDynamic().WithoutTags( "player", "trigger", "ragdoll", "playerclip" ).Run();
		to = ground.Hit && !ground.StartedSolid ? ground.EndPosition + Vector3.Up * 2 : to.WithZ( Frame.Position.z + 2 );
		float time = from.Distance( to ) / (ThrowSpeed + Game.Random.Float( ThrowFaster ));
		return new( (to - from) / time + Vector3.Up * Gravity / 2 * time, to, time, Game.Random.Float() < OftenFlat ? 180 : 90 );
	}

	void Fall( int board )
	{
		float time = _times[board];
		var (part, plan, thrown) = (Parts[board], Plan.Boards[board], _throws[board]);
		part.Enabled = time < thrown.Time;
		if ( !part.Enabled ) return;
		part.WorldPosition = plan.At.Position + thrown.Way * time - Vector3.Up * Gravity / 2 * time * time;
		part.WorldRotation = TurnedBy( thrown, Math.Clamp( time / thrown.Time * (thrown.Pitch > 90 ? 2 : 1), 0, 1 ) ) * plan.At.Rotation;
	}

	/// <summary>It tumbles away from the window.</summary>
	Rotation TurnedBy( Throw thrown, float share ) => Rotation.FromAxis( Frame.Rotation.Left, -thrown.Pitch * share );

	/// <summary>Someone nearby is quick at it.</summary>
	bool IsQuick => ZombiesMode.Alive( Scene ).Any( x => x.WorldPosition.Distance( Plan.Counter ) < BehindWide && ZombiesMode.Has( x, Perk.SpeedCola ) );

	/// <summary>Boards rise from where they lie outside, wait a moment, and slam into place.</summary>
	void FloatIn( int board, float before )
	{
		float time = _times[board];
		var (part, plan, thrown) = (Parts[board], Plan.Boards[board], _throws[board]);
		part.Enabled = true;
		if ( time > 10 )
		{
			(part.WorldPosition, part.WorldRotation) = (plan.At.Position, plan.At.Rotation);
			return;
		}
		var (turn, hang, slam) = IsQuick ? (QuickTurn, QuickHang, QuickSlam) : (TurnTime, HangTime, SlamTime);
		float slams = turn + hang, done = slams + slam;
		var ready = thrown.Lands.WithZ( plan.At.Position.z );
		part.WorldPosition = Vector3.Lerp( Vector3.Lerp( thrown.Lands, ready, Math.Clamp( time / RiseTime, 0, 1 ) ), plan.At.Position, Math.Clamp( (time - slams) / slam, 0, 1 ) );
		part.WorldRotation = TurnedBy( thrown, 1 - Math.Clamp( time / turn, 0, 1 ) ) * plan.At.Rotation;
		if ( before >= done || time < done ) return;
		Sounds?.PlayAt( "board_slam", plan.At.Position );
		EffectSystem.Play( Scene, Splinters, plan.At.Position );
	}
}
