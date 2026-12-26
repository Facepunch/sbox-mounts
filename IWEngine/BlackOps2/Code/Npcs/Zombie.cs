using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;

namespace BlackOps2;

/// <summary>
/// A zombie or special enemy: picks a victim, runs straight at it and claws when it's close enough. It
/// remembers its victim out of sight, and wanders when there is nobody.
/// </summary>
[Title( "Zombie" ), Category( "Black Ops II" ), Icon( "skull" )]
public sealed partial class Zombie : BaseNpc
{
	/// <summary>A target can still step out of a swing that has begun.</summary>
	const float HitMargin = 24;

	[Property] public string AnimationGraph { get; set; }
	/// <summary>Looks to pick from. Heads are separate models that follow the body's bones.</summary>
	[Property] public List<string> Bodies { get; set; } = [];
	[Property] public List<string> Heads { get; set; } = [];
	[Property] public SkinnedModelRenderer Head { get; set; }

	[Property] public ZombieClip Idle { get; set; }
	[Property] public List<ZombieClip> Gaits { get; set; } = [];
	[Property] public List<ZombieClip> Attacks { get; set; } = [];
	[Property] public List<ZombieClip> Deaths { get; set; } = [];

	[Property] public ZombieFall Fall { get; set; }

	[Property] public ZombieVoice Voice { get; set; } = new();

	[Property] public float Damage { get; set; } = 50;
	/// <summary>Its health goes by the round.</summary>
	[Property] public bool IsOrdinary { get; set; }
	[Property] public float AttackRange { get; set; } = 60;
	/// <summary>How far away a victim has to get to be forgotten.</summary>
	[Property] public float ChaseRange { get; set; } = 6000;

	[Sync( SyncFlags.FromHost )] int Body { get; set; } = -1;
	[Sync( SyncFlags.FromHost )] int Face { get; set; } = -1;
	[Sync( SyncFlags.FromHost )] string Clip { get; set; }
	[Sync( SyncFlags.FromHost )] bool Dying { get; set; }

	/// <summary>Sandbox lets players go through whatever has this tag, which its cameras use. The rest of the world still stops it.</summary>
	internal const string PassableTag = "camera_entity";
	/// <summary>Two things that both have this don't touch: zombies, and the walls that only stop players.</summary>
	internal const string ThroughTag = "constraint";

	string _shownClip;
	/// <summary>How many times it was posed. It shows itself after the first few, or it would stand there for a moment before it digs itself out.</summary>
	int _poses;
	const int PosesToShow = 2;
	bool _loading, _fallen;
	/// <summary>It has a body to act with.</summary>
	bool _ready;
	GameObject _victim;
	ZombieClip _gait, _attack;
	TimeSince _attackTime;
	TimeUntil _nextAttack, _nextPath, _corpseGone;
	int _hits;
	/// <summary>The round it came with, and how fast it goes. Those from the spawn menu have none.</summary>
	int _round, _pace = -1;

	bool Hunts => _round > 0;
	internal bool IsDying => Dying || Health < 1;

	/// <summary>Make a new zombie part of a round.</summary>
	/// <param name="pace">0 to walk, 1 to run or 2 to sprint.</param>
	internal void Join( int round, int pace ) => (_round, _pace) = (round, pace);

	protected override void OnStart()
	{
		if ( Networking.IsHost && IsOrdinary ) Health = MaxHealth = RoundRules.Health( Hunts ? _round : ZombiesMode.CurrentRound );
		base.OnStart();
		if ( !Networking.IsHost ) return;

		if ( Bodies.Count > 0 ) Body = Game.Random.Int( 0, Bodies.Count - 1 );
		if ( Heads.Count > 0 ) Face = Game.Random.Int( 0, Heads.Count - 1 );
		// The nearest that this one can do
		_gait = _pace < 0 || Gaits.Count == 0 ? Game.Random.FromList( Gaits ) : Game.Random.FromArray( Gaits.GroupBy( x => Math.Abs( PaceOf( x ) - _pace ) ).MinBy( x => x.Key ).ToArray() );
		if ( _gait is not null && Movement.IsValid() ) Movement.WalkSpeed = Movement.RunSpeed = _gait.Speed;
		ChooseRise();
		Clip = (_rise ?? Idle)?.Name;
	}

	static int PaceOf( ZombieClip gait ) => gait.Name.Contains( "sprint" ) || gait.Name.Contains( "climbout" ) ? 2 : gait.Name.Contains( "run" ) ? 1 : 0;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Networking.IsHost )
		{
			if ( Dying )
			{
				if ( _corpseGone )
				{
					Shatter();
					FinishDeath();
				}
			}
			else if ( IsAtWindow ) ActAtWindow();
			else if ( _crosses ) ActCrossing();
			else if ( _attack is null && _reaction is null && !IsRising && Pace > 0.06f ) Clip = (Movement.IsValid() && Movement.IsMoving ? !_slid && _slide is not null ? _slide : _gait : IsCrawling && Crawls.Count > 0 ? _gait : Idle ?? _gait)?.Name;
			Bleed();
			TendWounds();
			if ( _ready && _rise is not null && !_rose && !Dying ) StartRising();
		}
		Show();
	}

	/// <summary>Bring what this machine shows in line with the host.</summary>
	void Show()
	{
		// It may just have left a body behind
		if ( !this.IsValid() || !Renderer.IsValid() ) return;
		if ( !_loading && Body >= 0 && Body < Bodies.Count )
		{
			_loading = true;
			Dress();
		}
		if ( _ready && _shownClip != Clip && Clip is not null && Renderer.Animation.IsValid )
		{
			ShowClip();
			_shownClip = Clip;
			StartCues();
		}
		if ( _ready ) UpdateClipTime();
		if ( _ready && _poses <= PosesToShow && _shownClip == Clip && ++_poses > PosesToShow )
		{
			Renderer.RenderOptions.Game = true;
			if ( Head.IsValid() ) Head.RenderOptions.Game = true;
		}
		if ( _ready ) UpdateSound();
		Dig();
		Wear();
		Tinge();
		Glow();
		if ( Dying ) LetGo();
	}

	int _spare;

	void ShowClip()
	{
		if ( !IsClipOf( Tears ) && !IsClipOf( Reaches ) && !IsClipOf( Climbs ) && !IsClipOf( Crossings ) )
		{
			Renderer.Animation.Parameters.Set( ClipGraph.State, Clip );
			return;
		}
		_spare = 1 - _spare;
		Renderer.Animation.Parameters.Set( ClipGraph.SpareClip( _spare ), Clip );
		Renderer.Animation.Parameters.Set( ClipGraph.State, ClipGraph.SpareState( _spare ) );
	}

	/// <summary>Stop being solid. Bullets go through while it falls, and hit the limbs once those are loose.</summary>
	void LetGo()
	{
		if ( _fallen ) return;
		_fallen = true;
		if ( GetComponentInChildren<CapsuleCollider>() is { } hull ) hull.Enabled = false;
		foreach ( var hitboxes in GetComponentsInChildren<ModelHitboxes>() ) hitboxes.Enabled = false;
	}

	async void Dress()
	{
		try
		{
			// It only shows once it can lose limbs, or the first ones after a start would keep theirs
			var gibs = LoadGibs( Bodies[Body] );
			var graph = await ClipGraph.LoadPreparedAsync( AnimationGraph );
			var body = await ModelLoader.LoadPreparedAsync( Bodies[Body] );
			var head = Face >= 0 && Face < Heads.Count ? await ModelLoader.LoadPreparedAsync( Heads[Face] ) : null;
			await gibs;
			if ( !this.IsValid() || !Renderer.IsValid() ) return;

			Renderer.UseAnimGraph = true;
			if ( !body.IsValid() || body.IsError ) return;
			Renderer.RenderOptions.Game = false;
			Renderer.Model = body;
			Renderer.Enabled = true;
			Renderer.Animation.Graph = graph;
			// The engine made the ragdoll ready before there was a model
			if ( Renderer.GetComponent<ModelPhysics>( true ) is { } ragdoll ) ragdoll.Model = body;
			if ( !Head.IsValid() || !head.IsValid() || head.IsError ) return;
			Head.RenderOptions.Game = false;
			Head.Model = head;
			Head.Enabled = true;
		}
		catch ( Exception e )
		{
			(Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.LogWarning( $"Couldn't load {DisplayName}: {e}" );
		}
		finally
		{
			_ready = true;
		}
	}

	internal Vector3 HeadPosition => Renderer.IsValid() && Renderer.TryGetBoneTransform( "j_head", out var head ) ? head.Position + Vector3.Up * 3 : EyePosition;

	protected override void Think()
	{
		if ( Dying || !_ready || IsRising || IsAtWindow || _crosses || !Movement.IsValid() ) return;
		if ( ZombiesMode.AreFrozen || !_stunned )
		{
			_attack = null;
			if ( ActiveSchedule is not null ) EndCurrentSchedule();
			Movement.Stop();
			return;
		}
		if ( Suffers() ) return;
		if ( _attack is not null )
		{
			Swing();
			return;
		}

		if ( FollowLure() ) return;

		var seen = Hunts ? null : Senses?.FindBestTarget();
		// Those of a round always know where everyone is
		if ( Hunts ) _victim = ZombiesMode.Current?.Prey( WorldPosition );
		else if ( seen.IsValid() ) _victim = seen;
		else if ( !IsLiveTarget( _victim ) || WorldPosition.Distance( _victim.WorldPosition ) > ChaseRange ) _victim = null;
		// Those on the ground are left alone
		if ( ZombiesMode.IsDown( _victim ) || ZombiesMode.IsHidden( _victim ) ) _victim = null;

		if ( !_victim.IsValid() )
		{
			base.Think();
			return;
		}
		if ( ActiveSchedule is not null ) EndCurrentSchedule();
		Chase();
	}

	TimeUntil _stunned = 0;

	/// <summary>Be somewhere else at once.</summary>
	internal void Warp( Vector3 at )
	{
		WorldPosition = at;
		GameObject.Transform.ClearInterpolation();
		if ( GetComponent<NavMeshAgent>( true ) is { Enabled: true } agent ) agent.SetAgentPosition( at );
	}

	/// <summary>Stand still for a while.</summary>
	internal void Stun( float time ) => _stunned = time;

	protected override BaseSchedule SelectSchedule() => GetSchedule<WanderSchedule>();

	void Chase()
	{
		if ( InReach( AttackRange ) )
		{
			Movement.Stop();
			TurnTo( _victim );
			if ( _nextAttack && Attacks.Count > 0 )
			{
				_attack = Game.Random.FromList( IsCrawling && CrawlAttacks.Count > 0 ? CrawlAttacks : Attacks );
				_attackTime = 0;
				_hits = 0;
				Clip = _attack.Name;
			}
			return;
		}

		if ( !_nextPath ) return;
		_nextPath = 0.2f;
		bool leads = FindWay( _victim.WorldPosition, _victim );
		if ( GoToWindow() ) return;
		// It may just have given up on a window
		if ( leads && _aim >= 0 )
		{
			TakeWay();
			return;
		}
		var goal = Movement.ProjectPoint( _victim.WorldPosition ) ?? _victim.WorldPosition;
		Movement.MoveTo( goal, AttackRange * 0.6f, Stride );
	}

	/// <summary>Carry on with an attack, hurting the victim when the animation says so.</summary>
	void Swing()
	{
		if ( _victim.IsValid() ) TurnTo( _victim );
		if ( Pace < 1 ) _attackTime = _attackTime + (Pace - 1) * Time.Delta;
		if ( _hits < _attack.Hits.Length && _attackTime >= _attack.Hits[_hits] )
		{
			_hits++;
			if ( IsLiveTarget( _victim ) && InReach( AttackRange + HitMargin ) ) Hurt( _victim );
		}
		if ( _attackTime < _attack.Duration ) return;

		_attack = null;
		// A moment in between lets the same swing start over
		_nextAttack = 0.3f;
	}

	bool InReach( float range )
	{
		var offset = _victim.WorldPosition - WorldPosition;
		return offset.WithZ( 0 ).Length <= range && MathF.Abs( offset.z ) < 80;
	}

	void Hurt( GameObject victim )
	{
		var damage = new DamageInfo { Damage = Damage, Attacker = GameObject, Weapon = GameObject, Origin = EyePosition, Position = victim.WorldPosition + Vector3.Up * 40 };
		damage.Tags.Add( "slash" );
		victim.GetComponentInParent<IDamageable>()?.OnDamage( damage );
	}

	void TurnTo( GameObject target )
	{
		var direction = (target.WorldPosition - WorldPosition).WithZ( 0 );
		if ( direction.Length < 1 ) return;
		WorldRotation = Rotation.Slerp( WorldRotation, Rotation.LookAt( direction ), MathF.Min( 1, Time.Delta * 8 ) );
	}

	protected override void OnDamaging( IDamageable.DamageEvent hit )
	{
		base.OnDamaging( hit );
		_healthBefore = Health;
		if ( ZombiesMode.KillsAtOnce ) hit.AcceptedDamage = MathF.Max( hit.AcceptedDamage, Health + 1 );
		if ( !IsOrdinary ) return;
		// Explosions keep up with the rounds a little
		if ( hit.DamageInfo.Tags.Contains( "explosion" ) ) hit.AcceptedDamage += CurrentRound * (hit.DamageInfo.Weapon.IsValid() && hit.DamageInfo.Weapon.GetComponent<Claymore>().IsValid() ? Game.Random.Float( MostBlastPerRound, MostBlastPerRound * 2 ) : Game.Random.Float( MostBlastPerRound ));
		if ( ZombiesMode.Current is { InstaKill: true } ) hit.AcceptedDamage = MathF.Max( hit.AcceptedDamage, Health + 1 );
	}

	const float MostBlastPerRound = 100;
	int CurrentRound => Hunts ? _round : ZombiesMode.CurrentRound;

	/// <summary>Die of a nuke.</summary>
	internal void Perish()
	{
		// Their heads pop
		Lose( Gibs.Head, Vector3.Up, null );
		((IDamageable)this).OnDamage( new DamageInfo { Damage = Health + 1, Position = EyePosition } );
	}

	TimeSince _sincePaid = 1;

	bool _counted;

	/// <summary>Pay for the kill right when it happens: the engine only reports a death after its animation.</summary>
	void CountKill( IDamageable.DeathEvent death )
	{
		if ( _counted ) return;
		_counted = true;
		if ( _crosses || IsAtWindow ) Hold( false );
		ZombiesMode.Current?.Score( this, death.Instigator, death.DamageInfo.Tags, true );
	}

	protected override void OnDeath( IDamageable.DeathEvent death )
	{
		CountKill( death );
		base.OnDeath( death );
	}

	protected override void OnDamaged( IDamageable.DamageEvent hit )
	{
		base.OnDamaged( hit );
		TearOff( hit.DamageInfo, hit.AcceptedDamage );
		// All pellets of a shot count as one hit
		if ( Health >= 1 && _sincePaid > 0.03f && !hit.DamageInfo.Tags.Contains( BleedTag ) && !hit.DamageInfo.Tags.Contains( QuietTag ) )
		{
			_sincePaid = 0;
			ZombiesMode.Current?.Score( this, hit.Instigator, hit.DamageInfo.Tags, false );
		}
		if ( Voice.Pain is not null && _nextPain && !Dying && Health > 0 )
		{
			_nextPain = 1.5f;
			CryOut();
		}
		if ( hit.DamageInfo.Tags.Contains( Gun.HeadshotTag ) ) HeadHit( hit.DamageInfo.Position );
		// Turn on whoever did it, unless it was another zombie
		var source = hit.Instigator;
		if ( source.IsValid() && source != GameObject && source.GetComponentInParent<Zombie>() is null && IsLiveTarget( source ) ) _victim = source;
	}

	protected override bool BeginDeathSequence( IDamageable.DeathEvent death )
	{
		CountKill( death );
		var buried = DieInGround();
		var doom = buried is null ? DoomClip() : null;
		ShowDoom();
		var deaths = (buried ?? doom) is { } chosen ? [chosen] : IsCrawling ? CrawlDeaths : Deaths;
		if ( buried is null && doom is null && Fall == ZombieFall.Limp || deaths.Count == 0 )
		{
			Drop();
			return false;
		}
		var clip = Game.Random.FromList( deaths );
		EndCurrentSchedule();
		if ( Movement.IsValid() ) Movement.Stop();
		_attack = null;
		Clip = clip.Name;
		_corpseGone = clip == doom ? DoomTime( clip ) : clip.LimpAt;
		Dying = true;
		return true;
	}

	/// <summary>Die on the spot, with nothing to see but the body.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Drop()
	{
		LetGo();
		Say( Voice.Death );
	}

	// The engine leaves the body itself behind, on every machine
	protected override GameObject CreateRagdoll()
	{
		if ( Fall == ZombieFall.Vanish || LeavesNothing || StaysBuried || !Renderer.IsValid() || !Renderer.Model.IsValid() ) return null;
		var body = base.CreateRagdoll();
		if ( !body.IsValid() ) return body;
		body.Tags.Add( PassableTag );
		_corpse = body.GetComponentInChildren<SkinnedModelRenderer>();
		BloodStains.Copy( Renderer, _corpse );
		return body;
	}
}
