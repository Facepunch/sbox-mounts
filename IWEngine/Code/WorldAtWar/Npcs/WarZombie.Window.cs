namespace IWEngine.WorldAtWar;

// Windows with boards: zombies tear those off one by one, claw through at whoever is close, and climb in
public sealed partial class WarZombie
{
	enum WindowStep { None, Go, Wait, Tear, Reach, Taunt }

	/// <summary>Ways to tear off boards, to reach through a window and to be angry about it.</summary>
	[Property] public List<ZombieClip> Tears { get; set; } = [];
	[Property] public List<ZombieClip> Reaches { get; set; } = [];
	[Property] public List<ZombieClip> Taunts { get; set; } = [];

	const float WaitTime = 0.3f, SettleTime = 0.25f, WindowArrival = 16, WindowTake = 70;
	/// <summary>How long it may take to get to its place, and to look for another way after that didn't work.</summary>
	const float LongWalk = 3, WindowPause = 1.5f;
	const float ReachChance = 0.5f, TauntChance = 0.1f;

	BarredWindow _window;
	WindowStep _step, _lastStep;
	ZombieClip _stepClip;
	int _spot, _board = -1;
	float _stepTime, _stepLength;
	bool _broke;
	TimeSince _sinceGo;
	TimeUntil _nextWindow = 0;
	Vector3 _from, _stay;

	/// <summary>Whether it stands at a window and is busy with that.</summary>
	internal bool IsAtWindow => _step > WindowStep.Go;
	/// <summary>Whether it has a place at a window.</summary>
	internal bool Holds( BarredWindow window, int spot ) => this.IsValid() && !IsDying && _window == window && _spot == spot;
	internal bool Pulls( BarredWindow window, int board ) => this.IsValid() && !IsDying && _window == window && _board == board;

	/// <summary>Turn to a window if the way to its victim leads through one with boards.</summary>
	/// <returns>Whether it goes there.</returns>
	bool GoToWindow()
	{
		if ( Tears.Count == 0 ) return false;
		if ( _step == WindowStep.None )
		{
			if ( !_nextWindow || _ahead is not { } window || window.IsOpen ) return false;
			if ( window.FindSpot( this ) is not { } spot )
			{
				// The others go first
				Movement.Stop();
				TurnTo( window.GameObject );
				return true;
			}
			(_window, _spot, _step, _sinceGo) = (window, spot, WindowStep.Go, 0);
		}
		if ( !_window.IsValid() || _window.IsOpen )
		{
			LeaveWindow();
			return false;
		}
		var place = _window.PlaceOf( _spot );
		float left = (place - WorldPosition).WithZ( 0 ).Length;
		if ( left < WindowArrival || _sinceGo > LongWalk && left < WindowTake )
		{
			Movement.Stop();
			Movement.Enabled = false;
			if ( GetComponent<NavMeshAgent>( true ) is { } agent ) agent.Enabled = false;
			(_from, _stay) = (WorldPosition, GroundAt( place ));
			NextStep();
			return true;
		}
		if ( _sinceGo > LongWalk * 2 )
		{
			LeaveWindow();
			_nextWindow = WindowPause;
			return false;
		}
		if ( !_nextPath ) return true;
		_nextPath = PathStep;
		Movement.MoveTo( Movement.ProjectPoint( place ) ?? place, 4, Stride );
		return true;
	}

	void NextStep()
	{
		_lastStep = _step;
		_board = -1;
		if ( !_window.IsValid() || _window.IsOpen )
		{
			LeaveWindow();
			return;
		}
		// They only think of it after they've torn something off
		if ( _lastStep == WindowStep.Tear )
		{
			if ( Reaches.Count > 0 && !IsCrawling && Game.Random.Float() < ReachChance && _window.PreyOf( WorldPosition ) is { } prey )
			{
				_victim = prey;
				_hits = 0;
				Do( WindowStep.Reach, Game.Random.FromList( Reaches ) );
				return;
			}
			if ( Taunts.Count > 0 && !IsCrawling && Game.Random.Float() < TauntChance )
			{
				Do( WindowStep.Taunt, Game.Random.FromList( Taunts ) );
				return;
			}
		}
		if ( _window.FindBoard( WorldPosition ) is { } board && TearClip( board ) is { } tear )
		{
			_board = board;
			Do( WindowStep.Tear, tear );
			return;
		}
		// Others have their hands on the last ones
		Do( WindowStep.Wait, null, WaitTime );
		Clip = (IsCrawling ? _gait : Idle ?? _gait)?.Name;
	}

	void Do( WindowStep step, ZombieClip clip, float length = 0 )
	{
		(_step, _stepClip, _stepTime, _stepLength, _broke) = (step, clip, 0, clip?.Duration ?? length, false);
		if ( clip is not null ) Clip = clip.Name;
	}

	/// <summary>Boards have numbers on the later maps, and the animations as well. On the others any will do.</summary>
	ZombieClip TearClip( int board )
	{
		if ( IsCrawling && CrawlTears.Count > 0 )
		{
			var low = $"_boardtear_crawl_{BarredWindow.SpotNames[_spot]}_";
			return CrawlTears.FirstOrDefault( x => x.Name.EndsWith( $"{low}{_window.Plan.Numbers[board]}" ) ) ?? Game.Random.FromArray( CrawlTears.Where( x => x.Name.Contains( low ) ).DefaultIfEmpty( CrawlTears[0] ).ToArray() );
		}
		var name = $"_boardtear_{BarredWindow.SpotNames[_spot]}_{_window.Plan.Numbers[board]}";
		return Tears.FirstOrDefault( x => x.Name.EndsWith( name ) ) ?? Game.Random.FromArray( Tears.Where( x => x.Name.Contains( "door_tear" ) ).DefaultIfEmpty( Tears[0] ).ToArray() );
	}

	/// <summary>Stand there and carry on, on the host.</summary>
	void ActAtWindow()
	{
		if ( !_window.IsValid() )
		{
			LeaveWindow();
			return;
		}
		_stepTime += Time.Delta;
		WorldRotation = Rotation.Slerp( WorldRotation, _window.Frame.Rotation, MathF.Min( 1, Time.Delta * 10 ) );
		_from = Vector3.Lerp( _from, _stay, MathF.Min( 1, Time.Delta / SettleTime ) );
		WorldPosition = _from;
		Hold( true );
		if ( _step == WindowStep.Tear && !_broke && _stepTime >= _stepClip.BreaksAt )
		{
			_broke = true;
			ZombiesMode.Current?.Tear( _window, _board );
			_board = -1;
		}
		if ( _step == WindowStep.Reach && _hits < _stepClip.Hits.Length && _stepTime >= _stepClip.Hits[_hits] )
		{
			_hits++;
			if ( _window.PreyOf( WorldPosition ) is { } prey ) Hurt( prey );
		}
		if ( _stepTime >= _stepLength ) NextStep();
	}

	/// <summary>Walk by itself again.</summary>
	void LeaveWindow()
	{
		bool acted = IsAtWindow;
		(_window, _step, _board, _stepClip) = (null, WindowStep.None, -1, null);
		_aim = -1;
		if ( acted ) WalkAgain();
	}
}
