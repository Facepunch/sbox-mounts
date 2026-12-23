namespace BlackOps2;

// Windows with boards: zombies tear those off one by one, reach through at whoever is close, and climb in
public sealed partial class Zombie
{
	enum WindowStep { None, Go, Wait, Grab, Hold, Pull, Reach, Climb }

	[Property] public List<ZombieClip> Tears { get; set; } = [];
	[Property] public List<ZombieClip> Reaches { get; set; } = [];
	[Property] public List<ZombieClip> Climbs { get; set; } = [];

	const float HoldTime = 0.4f, WaitTime = 0.3f, SettleTime = 0.25f, WindowArrival = 16, WindowTake = 70;
	/// <summary>How long it may take to get to its place, and to look for another way after that didn't work.</summary>
	const float LongWalk = 3, WindowPause = 1.5f;
	const float ReachChance = 0.4f;

	BarredWindow _window;
	WindowStep _step, _lastStep;
	ZombieClip _stepClip;
	int _spot, _board = -1;
	float _stepTime, _stepLength;
	bool _broke;
	TimeSince _sinceGo;
	TimeUntil _nextWindow = 0;
	Vector3 _offset, _stay;

	/// <summary>Whether its animation says where it goes.</summary>
	internal bool IsAtWindow => _step > WindowStep.Go;
	internal bool IsClimbingIn( BarredWindow window ) => this.IsValid() && !IsDying && _step == WindowStep.Climb && _window == window;

	/// <summary>Whether it has a place at a window.</summary>
	internal bool Holds( BarredWindow window, int spot ) => this.IsValid() && !IsDying && _window == window && _spot == spot;
	internal bool Pulls( BarredWindow window, int board ) => this.IsValid() && !IsDying && _window == window && _board == board;

	/// <summary>Turn to a window if the way to its victim leads through one.</summary>
	/// <returns>Whether it goes there.</returns>
	bool GoToWindow()
	{
		if ( Tears.Count == 0 || Climbs.Count == 0 ) return false;
		if ( _step == WindowStep.None )
		{
			if ( !_nextWindow || BarredWindow.OnWay( Scene, WorldPosition, _victim.WorldPosition ) is not { } window ) return false;
			if ( window.FindSpot( this ) is not { } spot )
			{
				// The others go first
				Movement.Stop();
				TurnTo( window.GameObject );
				return true;
			}
			(_window, _spot, _step, _sinceGo) = (window, spot, WindowStep.Go, 0);
		}
		if ( !_window.IsValid() )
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
			NextStep();
			return true;
		}
		if ( _sinceGo > LongWalk * 2 )
		{
			LeaveWindow();
			_nextWindow = WindowPause;
			return false;
		}
		Movement.MoveTo( Movement.ProjectPoint( place ) ?? place, 4, Stride );
		return true;
	}

	void NextStep()
	{
		_lastStep = _step;
		_board = -1;
		if ( !_window.IsValid() )
		{
			LeaveWindow();
			return;
		}
		if ( _lastStep != WindowStep.Reach && !IsCrawling && Reaches.Count > 0 && Game.Random.Float() < ReachChance && _window.PreyInReach() is { } prey )
		{
			_victim = prey;
			_hits = 0;
			Do( WindowStep.Reach, Game.Random.FromList( Reaches ) );
			return;
		}
		if ( _window.FindBoard() is { } board && TearClip( board, "grab" ) is { } grab )
		{
			_board = board;
			Do( WindowStep.Grab, grab );
			return;
		}
		if ( !_window.IsOpen || !_window.LetIn() )
		{
			Do( WindowStep.Wait, null, WaitTime );
			Clip = (IsCrawling ? _gait : Idle ?? _gait)?.Name;
			return;
		}
		Do( WindowStep.Climb, ClimbClip() );
	}

	void Do( WindowStep step, ZombieClip clip, float length = 0 )
	{
		// Something may have moved it since the last time
		if ( !IsAtWindow ) _stay = WorldPosition;
		WorldPosition = _stay;
		(_step, _stepClip, _stepTime, _stepLength, _broke) = (step, clip, 0, clip?.Duration ?? length, false);
		if ( clip is null ) return;
		Clip = clip.Name;
		_offset = clip.Way.Count > 0 ? WorldPosition - _window.At( clip.Way[0] + SideOf( clip ) ) : Vector3.Zero;
	}

	/// <summary>Those who crawl only know how to do it from the middle.</summary>
	Vector3 SideOf( ZombieClip clip ) => clip.Name.Contains( "crawl_boardtear" ) ? BarredWindow.Spots[_spot].WithX( 0 ) - BarredWindow.Spots[0].WithX( 0 ) : Vector3.Zero;

	ZombieClip TearClip( int board, string what )
	{
		var name = IsCrawling ? $"_crawl_boardtear_aligned_m_{board + 1}_{what}" : $"zombie_boardtear_aligned_{BarredWindow.SpotNames[_spot]}_{board + 1}_{what}";
		return Tears.FirstOrDefault( x => x.Name.EndsWith( name ) );
	}

	ZombieClip ClimbClip()
	{
		var side = BarredWindow.SpotNames[_spot];
		int pace = _gait is null ? 0 : PaceOf( _gait );
		string start = IsCrawling ? "_crawl_barricade_enter_" : "zombie_barricade_enter_", hurry = pace switch { 2 => "sprint_", 1 => "run_", _ => "" };
		// There are none for the middle that suit those who crawl, and only quick ones for those who run
		if ( side == "m" && IsCrawling ) side = Game.Random.Float() < 0.5f ? "l" : "r";
		var found = side == "m" ? Climbs.Where( x => x.Name.Contains( $"{start}m_" ) && (pace == 0 || x.Duration < 1.45f) ).ToArray() : Climbs.Where( x => x.Name.EndsWith( $"{start}{hurry}{side}" ) ).ToArray();
		return found.Length > 0 ? Game.Random.FromArray( found ) : Climbs[0];
	}

	/// <summary>Go where the animation says, on the host.</summary>
	void ActAtWindow()
	{
		if ( !_window.IsValid() )
		{
			LeaveWindow();
			return;
		}
		if ( ZombiesMode.AreFrozen || !_stunned ) return;
		_stepTime += Time.Delta * Pace;
		WorldRotation = Rotation.Slerp( WorldRotation, _window.Frame.Rotation, MathF.Min( 1, Time.Delta * 10 ) );
		if ( _stepClip is { Way.Count: > 1 } clip )
		{
			float along = Math.Clamp( _stepTime / clip.Duration, 0, 1 ) * (clip.Way.Count - 1);
			int step = Math.Min( (int)along, clip.Way.Count - 2 );
			_stay = _window.At( Vector3.Lerp( clip.Way[step], clip.Way[step + 1], along - step ) + SideOf( clip ) ) + _offset * MathF.Max( 0, 1 - _stepTime / SettleTime );
		}
		// It would fall otherwise
		WorldPosition = _stay;
		if ( _step == WindowStep.Pull && !_broke && _stepTime >= _stepClip.BreaksAt )
		{
			_broke = true;
			ZombiesMode.Current?.Tear( _window, _board );
		}
		if ( _step == WindowStep.Reach && _hits < _stepClip.Hits.Length && _stepTime >= _stepClip.Hits[_hits] )
		{
			_hits++;
			if ( _window.PreyInReach() is { } prey && !ZombiesMode.IsDown( prey ) ) Hurt( prey );
		}
		if ( _stepTime < _stepLength ) return;
		switch ( _step )
		{
			// Whatever it holds may be gone by now
			case WindowStep.Grab when _window.HasBoard( _board ):
				Do( WindowStep.Hold, null, HoldTime );
				break;
			case WindowStep.Hold when _window.HasBoard( _board ) && TearClip( _board, "pull" ) is { } pull:
				Do( WindowStep.Pull, pull );
				break;
			case WindowStep.Climb:
				LeaveWindow();
				_nextWindow = WindowPause;
				break;
			default:
				NextStep();
				break;
		}
	}

	/// <summary>Walk by itself again.</summary>
	void LeaveWindow()
	{
		bool acted = IsAtWindow;
		(_window, _step, _board, _stepClip) = (null, WindowStep.None, -1, null);
		if ( !acted ) return;
		if ( Scene.NavMesh.GetClosestPoint( WorldPosition, 60 ) is { } floor ) WorldPosition = floor;
		if ( GetComponent<NavMeshAgent>( true ) is { } agent )
		{
			agent.Enabled = true;
			agent.SetAgentPosition( WorldPosition );
		}
		if ( Movement.IsValid() ) Movement.Enabled = true;
		_nextPath = 0;
	}
}
