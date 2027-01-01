using Sandbox.Npcs;

namespace IWEngine;

// What he thinks, on the host
public abstract partial class BotSoldier
{
	const float Sight = 4500, SightAngle = 75, Hearing = 1100, LookTime = 0.2f, ForgetTime = 9, TurnSpeed = 420;
	const float StrikeReach = 60, GrenadeNear = 350, GrenadeFar = 1100, GrenadeDanger = 330;
	const float StuckTime = 1.2f, GetUpTime = 1.4f;
	TimeSince _sinceDown = 10;

	private protected GameObject _enemy;
	/// <summary>Where the enemy was when he was last seen.</summary>
	private protected Vector3 _seenAt;
	private protected TimeSince _sinceSeen = 100, _sinceFound = 0;
	TimeSince _sinceStuck = 0;
	private protected bool _sees;
	TimeUntil _nextLook, _nextShot, _nextMove, _nextThrow, _nextCall, _reloaded, _struck, _nextPath;
	int _clip, _burst, _grenades, _specials;
	/// <summary>Until he can see or think again after a flash or a stun.</summary>
	TimeUntil _dazed;

	/// <summary>He sees and hears nothing for a while.</summary>
	internal void Daze( float time )
	{
		_dazed = MathF.Max( _dazed, time );
		(_sees, _sinceFound) = (false, 0);
	}
	private protected Vector3? _goal;
	bool _runs;

	/// <summary>0 is easy, 1 like people and 2 hard.</summary>
	int Skill => Host?.Match?.Skill ?? 1;

	void Muster()
	{
		if ( Info is not { } gun ) return;
		_clip = gun.Numbers.ClipSize;
		(_grenades, _specials) = CountGrenades();
		_nextThrow = Game.Random.Float( 4, 12 );
		_nextLook = Game.Random.Float( LookTime );
		_nextCall = Game.Random.Float( 0, 4 );
	}

	// Everything is timed by itself, so that nothing waits for the engine's own ideas
	protected override void Think() { }

	/// <summary>Whether he would shoot at someone.</summary>
	bool IsEnemy( GameObject other )
	{
		if ( other == GameObject || !IsLiveTarget( other ) ) return false;
		if ( Playing?.AreEnemies( Fighter, other ) is { } fights ) return fights;
		if ( other.GetComponent<BotSoldier>() is { } soldier ) return soldier.Self?.Team != Self?.Team;
		return GetDisposition( other ) == Disposition.Hostile;
	}

	IEnumerable<GameObject> Others => Scene.GetAllComponents<PlayerController>().Select( x => x.GameObject ).Concat( Scene.GetAllComponents<BaseNpc>().Select( x => x.GameObject ) );

	/// <summary>Where to shoot someone, and what to look at to see whether they are there.</summary>
	private protected Vector3 ChestOf( GameObject other ) => SeatedChestOf( other ) ?? (other.GetComponent<BotSoldier>() is { } soldier ? soldier.Middle : other.GetComponent<PlayerController>() is { } player ? player.WorldPosition + Vector3.Up * player.CurrentHeight * 0.68f : other.WorldPosition + Vector3.Up * 40);

	/// <summary>The middle of someone's body, where soldiers aim. Any higher is the head of those who crouch or lie down.</summary>
	Vector3 BellyOf( GameObject other ) => SeatedChestOf( other ) is { } seated ? seated : other.GetComponent<PlayerController>() is { } player ? player.WorldPosition + Vector3.Up * MiddleOf( (player.Mode as PlayerMove)?.Stance ?? (player.IsDucking ? Stance.Crouched : Stance.Standing) ) : ChestOf( other );

	bool CanSee( GameObject other ) => CanSee( other, ChestOf( other ) );

	bool CanSee( GameObject other, Vector3 at ) => CanSeeFrom( EyesAt, other, at );

	bool CanSeeFrom( Vector3 eyes, GameObject other, Vector3 at )
	{
		var hit = Scene.Trace.Ray( eyes, at ).IgnoreGameObjectHierarchy( WholeOf( GameObject ) ).IgnoreGameObjectHierarchy( WholeOf( other ) ).WithCollisionRules( "bullet" ).WithoutTags( "playercontroller", "trigger", "playerclip", "projectile", PassableTag ).Run();
		return !hit.Hit && !SmokeCloud.Hides( Scene, eyes, at );
	}

	void Notice( GameObject other )
	{
		if ( _enemy == other )
		{
			_seenAt = other.WorldPosition;
			_sinceSeen = MathF.Min( _sinceSeen, 1 );
			return;
		}
		if ( _enemy.IsValid() && _sees && IsLiveTarget( _enemy ) ) return;
		(_enemy, _seenAt) = (other, other.WorldPosition);
		(_sinceSeen, _sinceFound) = (0, 0);
		_goal = null;
		if ( !_nextCall ) return;
		_nextCall = Game.Random.Float( 8, 20 );
		Say( "enemysighted" );
	}

	/// <summary>Everyone close by hears a shot.</summary>
	internal static void Hear( Scene scene, GameObject shooter, Vector3 at )
	{
		if ( !Networking.IsHost ) return;
		foreach ( var soldier in scene.GetAllComponents<BotSoldier>() )
			if ( !soldier._dead && soldier.GameObject != shooter && soldier.WorldPosition.Distance( at ) < Hearing && !soldier._enemy.IsValid() && soldier.IsEnemy( shooter ) ) soldier.Notice( shooter );
	}

	private protected void LookAround()
	{
		if ( !_nextLook ) return;
		_nextLook = LookTime;
		if ( _enemy.IsValid() && !IsEnemy( _enemy ) ) (_enemy, _sees) = (null, false);
		var forward = Eyes.ToRotation().Forward;
		GameObject best = null;
		float least = Sight;
		foreach ( var other in Others )
		{
			float distance = other.WorldPosition.Distance( WorldPosition );
			// Whoever he fights already stays more interesting
			float worth = other == _enemy ? distance * 0.6f : distance;
			if ( worth >= least || other != _enemy && distance > 120 && Vector3.GetAngle( forward, other.WorldPosition - WorldPosition ) > SightAngle || !IsEnemy( other ) || IsSafeFrom( other ) || !CanSee( other ) ) continue;
			(best, least) = (other, worth);
		}
		bool sees = best.IsValid();
		if ( sees && best != _enemy )
		{
			_sees = false;
			Notice( best );
		}
		_sees = sees && best == _enemy;
		if ( _sees ) (_seenAt, _sinceSeen) = (_enemy.WorldPosition, 0);
		else if ( _enemy.IsValid() && _sinceSeen > ForgetTime ) _enemy = null;
	}

	void Fight()
	{
		if ( !Movement.IsValid() || Info is not { } gun ) return;
		// The dead don't shoot, and he looks like one of them
		if ( IsDown ) _sinceDown = 0;
		if ( _sinceDown < GetUpTime )
		{
			(Aims, _sees, _goal) = (false, false, null);
			return;
		}
		if ( !_dazed )
		{
			(Aims, _goal) = (false, null);
			Movement.Stop();
			return;
		}
		if ( Host?.Match is { IsStill: true } )
		{
			Movement.Stop();
			Aims = false;
			return;
		}
		WatchCrossing();
		LookAround();
		if ( Reload > 0 && _reloaded )
		{
			Reload = 0;
			_clip = gun.Numbers.ClipSize;
		}
		// He needs his hands for that
		if ( IsCrossing )
		{
			Aims = false;
			return;
		}
		bool fights = _enemy.IsValid() && _sees;
		Aims = fights && _enemy.WorldPosition.Distance( WorldPosition ) > 250 && !_runs;
		if ( !FightsUpClose && Reload <= 0 && (_clip <= 0 || !_enemy.IsValid() && _clip < gun.Numbers.ClipSize / 2) ) StartReload( gun );
		Go( gun, fights );
		TurnAndAim( fights );
		if ( fights ) Attack( gun );
		else if ( _enemy.IsValid() && _sinceSeen is var since && since > 0.8f && since < 4 ) MaybeThrow( gun );
	}

	void StartReload( IGunInfo gun )
	{
		bool empty = _clip <= 0;
		float time = gun.Numbers.Segmented ? gun.Numbers.ReloadStartTime + gun.Numbers.ReloadTime * MathF.Max( 0, gun.Numbers.ClipSize - _clip - 1 ) + gun.Numbers.ReloadEndTime : empty && gun.Numbers.ReloadEmptyTime > 0 ? gun.Numbers.ReloadEmptyTime : gun.Numbers.ReloadTime;
		time *= ReloadScale;
		Reload = time;
		_reloaded = time;
		ShowReload( empty );
		if ( _enemy.IsValid() && Game.Random.Float() < 0.35f ) Say( "reloading" );
	}

	// Where to go

	float SpeedNow( IGunInfo gun ) => PlayerMove.Speed * gun.MoveScale * (_runs || !_enemy.IsValid() && _sprints ? SprintScale : 1) * (Stance == Stance.Crouched ? PlayerMove.CrouchScale : 1) * (Aims ? AimScale : 1);

	void Go( IGunInfo gun, bool fights )
	{
		if ( Leans != 0 && (!fights || _goal is not null || _runs) ) Leans = 0;
		if ( FindGrenade() is { } danger )
		{
			// Away from it, whatever else there is to do
			if ( !_runs )
			{
				_runs = true;
				_goal = Movement.ProjectPoint( WorldPosition + (WorldPosition - danger).WithZ( 0 ).Normal * GrenadeDanger * 1.5f );
				_nextPath = 0;
			}
			Stance = Stance.Standing;
		}
		else if ( Dodge() is { } aside )
		{
			_goal = Movement.ProjectPoint( aside );
			(_nextPath, Stance) = (0, Stance.Standing);
		}
		else if ( _runs )
		{
			_runs = false;
			_goal = null;
		}
		else if ( Playing?.Works( this, fights ) == true )
		{
			(_goal, Stance) = (null, Stance.Crouched);
			Movement.Stop();
			return;
		}
		else if ( fights ) MoveInFight( gun );
		else if ( _enemy.IsValid() )
		{
			// To where the enemy was last, unless there is a magazine to change first
			Stance = Stance.Standing;
			if ( Playing?.HoldPlaceOf( this ) is { } held ) (_enemy, _goal) = (null, held.Distance( WorldPosition ) < 100 ? null : _goal);
			else if ( Reload <= 0 && (_goal is not { } to || to.Distance( _seenAt ) > 80) ) SetGoal( _seenAt );
			if ( WorldPosition.Distance( _seenAt ) < 60 && _sinceSeen > 1.5f ) (_enemy, _goal) = (null, null);
		}
		else Wander();
		Walk( gun );
	}

	Vector3? FindGrenade()
	{
		foreach ( var (at, attacker) in Dangers() )
			if ( at.Distance( WorldPosition ) < GrenadeDanger && attacker != GameObject ) return at;
		return null;
	}

	/// <summary>He is in a hurry to get where he goes.</summary>
	bool _sprints;

	private protected void SetGoal( Vector3 to )
	{
		_sprints = Game.Random.Float() < 0.35f && to.Distance( WorldPosition ) > 500;
		_goal = Movement.ProjectPoint( to ) ?? to;
		_nextPath = 0;
		_sinceStuck = 0;
	}

	/// <summary>Step aside, come closer or crouch and hold still, by turns.</summary>
	void MoveInFight( IGunInfo gun )
	{
		if ( !_nextMove ) return;
		if ( FightsUpClose )
		{
			_nextMove = 0.4f;
			Stance = Stance.Standing;
			SetGoal( _enemy.WorldPosition );
			return;
		}
		_nextMove = Game.Random.Float( 0.7f, 2.2f );
		float distance = _enemy.WorldPosition.Distance( WorldPosition ), likes = gun.Numbers.Likes;
		var way = (_enemy.WorldPosition - WorldPosition).WithZ( 0 ).Normal;
		var side = way.Cross( Vector3.Up ) * (Game.Random.Float() < 0.5f ? 1 : -1);
		float luck = Game.Random.Float();
		if ( distance > likes * 1.4f && luck < 0.6f ) Set( WorldPosition + way * Game.Random.Float( 200, 400 ), Stance.Standing );
		else if ( luck < 0.55f ) Set( WorldPosition + side * Game.Random.Float( 80, 200 ) + way * Game.Random.Float( -60, 60 ), Stance.Standing );
		else Set( null, distance > 400 && (luck < 0.85f || StaysLow) ? Stance.Crouched : Stance.Standing );

		void Set( Vector3? to, Stance stance )
		{
			Stance = stance;
			// Nobody leaves what they are about to take
			if ( to is { } place ) SetGoal( Playing?.HoldPlaceOf( this ) is { } held ? held + (place - held).WithZ( 0 ).ClampLength( 90 ) : place );
			else
			{
				_goal = null;
				Movement.Stop();
				Leans = SideToLean();
			}
		}
	}

	/// <summary>Left or right, where the enemy can be seen from there too, or not at all.</summary>
	int SideToLean()
	{
		if ( !CanLean || StaysLow || Stance == Stance.Prone || Game.Random.Float() < 0.5f ) return 0;
		int side = Game.Random.Float() < 0.5f ? 1 : -1;
		return CanSeeFrom( EyesWhen( side * PlayerMove.MostLean ), _enemy, ChestOf( _enemy ) ) ? side : 0;
	}

	/// <summary>Look for trouble in a match, and take a walk now and then otherwise.</summary>
	void Wander()
	{
		Stance = Stance.Standing;
		if ( HasErrand() ) return;
		if ( _goal is not null || !_nextMove ) return;
		if ( Playing?.PlaceToGo( this ) is { } place )
		{
			_nextMove = Game.Random.Float( 0.2f, 1.5f );
			SetGoal( place );
			return;
		}
		_nextMove = Game.Random.Float( 3, 9 );
		if ( Scene.NavMesh.GetRandomPoint( WorldPosition, 700 ) is { } around ) SetGoal( around );
	}

	const float TryTime = 3, StepReach = 250;
	/// <summary>Where he has been trying to leave from, and for how long.</summary>
	Vector3 _triedAt;
	float _tried;

	/// <summary>Two on the roof of a car can be in each other's way for good, so he gets put where he'd hop down to.</summary>
	void StepOff( Vector3 goal )
	{
		var path = Scene.NavMesh.CalculatePath( new() { Start = WorldPosition, Target = goal } );
		foreach ( var point in path.Points )
		{
			if ( (point.Position - WorldPosition).WithZ( 0 ).Length < 40 ) continue;
			if ( point.Position.Distance( WorldPosition ) > StepReach ) return;
			WorldPosition = point.Position;
			GetComponent<NavMeshAgent>()?.SetAgentPosition( point.Position );
			_nextPath = 0;
			return;
		}
	}

	void Walk( IGunInfo gun )
	{
		if ( _goal is not { } goal ) return;
		if ( _velocity.WithZ( 0 ).Length > 25 ) _sinceStuck = 0;
		if ( WorldPosition.Distance( _triedAt ) > 60 ) (_triedAt, _tried) = (WorldPosition, 0);
		else if ( WorldPosition.Distance( goal ) > 100 ) _tried += Time.Delta;
		if ( _tried > TryTime )
		{
			_tried = 0;
			StepOff( goal );
		}
		// Right below or above it is still a long way
		if ( WorldPosition.WithZ( 0 ).Distance( goal.WithZ( 0 ) ) < 40 && MathF.Abs( WorldPosition.z - goal.z ) < 80 || _sinceStuck > StuckTime )
		{
			_goal = null;
			_nextMove = MathF.Min( _nextMove, 0.5f );
			Movement.Stop();
			return;
		}
		if ( !_nextPath ) return;
		_nextPath = 0.4f;
		Movement.MoveTo( goal, 24, SpeedNow( gun ) );
	}

	// What to do about the enemy

	private protected Vector3 _wobble;
	/// <summary>The enemy's belly isn't behind anything.</summary>
	bool _seesBelly;
	private protected TimeUntil _nextWobble;

	void TurnAndAim( bool fights )
	{
		Angles wanted;
		if ( _enemy.IsValid() && (_sees || _sinceSeen < 2.5f) && !_runs )
		{
			if ( _nextWobble )
			{
				_nextWobble = 0.35f;
				// People miss sideways more than up, where the head is
				_wobble = Vector3.Random * new Vector3( 1, 1, 0.5f );
				_seesBelly = _sees && CanSee( _enemy, BellyOf( _enemy ) );
			}
			var at = !_sees ? _seenAt + Vector3.Up * 45 : _seesBelly ? BellyOf( _enemy ) : ChestOf( _enemy );
			wanted = Rotation.LookAt( at + _wobble * ErrorAt( at.Distance( EyesAt ) ) - EyesAt ).Angles();
		}
		else if ( _velocity.WithZ( 0 ).Length > Moving ) wanted = new( 0, _velocity.EulerAngles.yaw, 0 );
		else wanted = new( 0, Eyes.yaw + MathF.Sin( Time.Now * 0.7f + Id.GetHashCode() % 7 ) * 25 * Time.Delta, 0 );
		float step = TurnSpeed * (Skill + 1) / 2 * Time.Delta;
		Eyes = new( Eyes.pitch.Approach( wanted.pitch, step ), Eyes.yaw + Math.Clamp( MathX.DeltaDegrees( Eyes.yaw, wanted.yaw ), -step, step ), 0 );
		// The feet follow when he moves, or can't twist any further
		float off = MathX.DeltaDegrees( Facing, Eyes.yaw );
		if ( _velocity.WithZ( 0 ).Length > Moving ) Facing += off * MathF.Min( 1, Time.Delta * 10 );
		else if ( MathF.Abs( off ) > 50 ) Facing += off * MathF.Min( 1, Time.Delta * 6 );
	}

	/// <summary>How far off he aims, which gets better the longer he sees someone.</summary>
	private protected float ErrorAt( float distance )
	{
		float first = Skill switch { 0 => 7, 1 => 4.5f, _ => 2.5f }, best = Skill switch { 0 => 2.4f, 1 => 1.2f, _ => 0.5f }, settles = Skill switch { 0 => 3, 1 => 1.8f, _ => 1 };
		float degrees = MathX.Lerp( first, best, Math.Clamp( _sinceFound / settles, 0, 1 ) );
		return distance * MathF.Tan( degrees.DegreeToRadian() );
	}

	private protected float Reaction => Skill switch { 0 => 0.9f, 1 => 0.5f, _ => 0.25f };

	void Attack( IGunInfo gun )
	{
		float distance = _enemy.WorldPosition.Distance( WorldPosition );
		if ( distance < StrikeReach && _struck )
		{
			_struck = 1;
			_nextShot = gun.Numbers.MeleeTime;
			var strike = new DamageInfo { Damage = gun.Numbers.MeleeDamage, Attacker = GameObject, Weapon = GameObject, Origin = EyesAt, Position = ChestOf( _enemy ) };
			strike.Tags.Add( MeleeTag );
			ShowSwing( true );
			_enemy.GetComponentInParent<IDamageable>()?.OnDamage( strike );
			return;
		}
		if ( FightsUpClose || Reload > 0 || !_nextShot || _sinceFound < Reaction || !_struck ) return;
		// Not before the gun points at them
		if ( Vector3.GetAngle( Eyes.ToRotation().Forward, ChestOf( _enemy ) - EyesAt ) > 14 ) return;
		if ( distance > gun.Numbers.Reach ) return;
		Shoot( gun );
		float pause = gun.Numbers.FireTime;
		if ( gun.IsBolt ) pause += gun.Numbers.RechamberTime + Game.Random.Float( 0.1f, 0.6f );
		else if ( !gun.IsAutomatic ) pause = MathF.Max( pause, 0.2f ) + Game.Random.Float( 0.05f, 0.35f );
		else if ( --_burst <= 0 )
		{
			// Short bursts for those who are far away
			_burst = distance < 300 ? Game.Random.Int( 8, 16 ) : Game.Random.Int( 3, 7 );
			pause += Game.Random.Float( 0.25f, 0.7f );
		}
		_nextShot = pause * ShotScale;
	}

	void Shoot( IGunInfo gun )
	{
		_clip--;
		var way = Eyes.ToRotation().Forward;
		var ray = new Ray( EyesAt, (way + Vector3.Random * MathF.Tan( MathF.Max( gun.Numbers.AimSpread, 0.4f ).DegreeToRadian() )).Normal );
		if ( gun.Launches )
		{
			Launch( ray );
			ShowShot( ray.Position + ray.Forward * 1000, Vector3.Up, null, null, false, true, false );
			return;
		}
		if ( !IsQuiet ) Hear( Scene, GameObject, WorldPosition );
		if ( gun.Numbers.Pellets == 1 )
		{
			Hit( gun, ray, true );
			return;
		}
		for ( int i = 0; i < gun.Numbers.Pellets; i++ ) Hit( gun, new Ray( EyesAt, (way + Vector3.Random * MathF.Tan( gun.Numbers.AimSpread.DegreeToRadian() )).Normal ), i == 0 );
	}

	/// <summary>One bullet, or one pellet of many.</summary>
	/// <param name="first">The one that the shot is shown with.</param>
	void Hit( IGunInfo gun, Ray ray, bool first )
	{
		foreach ( var (hit, amount, head, push) in Follow( ray ) )
		{
			if ( first ) ShowShot( hit.EndPosition, hit.Normal, hit.GameObject, hit.Surface, hit.Hit, _clip == 0, head );
			else if ( hit.Hit ) ShowPellet( hit.EndPosition, hit.Normal, hit.GameObject, hit.Surface );
			first = false;
			if ( !hit.Hit || !hit.GameObject.IsValid() ) continue;
			var damage = new DamageInfo { Damage = amount, Attacker = GameObject, Weapon = GameObject, Origin = ray.Position, Position = hit.HitPosition, Hitbox = hit.Hitbox, Impulse = ray.Forward * push };
			damage.Tags.Add( "bullet" );
			if ( head ) damage.Tags.Add( HeadTag );
			hit.GameObject.GetComponentInParent<IDamageable>()?.OnDamage( damage );
		}
	}

	/// <summary>Get someone out from behind a corner.</summary>
	void MaybeThrow( IGunInfo gun )
	{
		if ( _grenades + _specials <= 0 || !_nextThrow || Reload > 0 || GrenadeOf( _grenades > 0 ) is not { } grenade ) return;
		var way = _seenAt - EyesAt;
		float distance = way.WithZ( 0 ).Length;
		if ( distance is < GrenadeNear or > GrenadeFar ) return;
		_nextThrow = Game.Random.Float( 10, 25 );
		if ( _grenades > 0 ) _grenades--;
		else _specials--;
		// As far as it has to go, at the angle that people throw at
		const float Gravity = 800, Angle = 35;
		float reach = MathF.Sqrt( distance * 0.85f * Gravity / MathF.Sin( 2 * Angle.DegreeToRadian() ) );
		var throws = (way.WithZ( 0 ).Normal * MathF.Cos( Angle.DegreeToRadian() ) + Vector3.Up * MathF.Sin( Angle.DegreeToRadian() )) * MathF.Min( reach, grenade.Numbers.ThrowSpeed * 1.1f );
		// Not into the wall right in front of him
		if ( Scene.Trace.Ray( EyesAt, EyesAt + throws * 0.25f ).Radius( 4 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "playercontroller", "trigger", "playerclip" ).Run().Hit ) return;
		_nextShot = 1;
		ShowSwing( false );
		Throw( grenade, EyesAt + throws.Normal * 16, throws );
		if ( _nextCall ) Say( ThrowLine( grenade ) );
	}
}
