using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;

namespace IWEngine.WorldAtWar;

/// <summary>
/// A zombie or hellhound: digs itself out of the ground, picks a victim, runs straight at it and claws when it's close
/// enough. It remembers its victim out of sight, and wanders when there is nobody.
/// </summary>
[Title( "World at War Zombie" ), Category( "World at War" ), Icon( "skull" )]
public sealed partial class WarZombie : BaseNpc, IBlastTarget
{
	/// <summary>A target can still step out of a swing that has begun.</summary>
	const float HitMargin = 24;
	const float PathStep = 0.2f, SwingGap = 0.3f, PainGap = 1.5f;
	/// <summary>Sandbox lets players go through whatever has this tag, which its cameras use. The rest of the world still stops it.</summary>
	internal const string PassableTag = "camera_entity";
	/// <summary>Bodies whose hips are lower than this stay in the ground.</summary>
	const float Buried = 4;

	[Property] public string AnimationGraph { get; set; }
	/// <summary>Looks to pick from. Heads are separate models that follow the body's bones.</summary>
	[Property] public List<string> Bodies { get; set; } = [];
	[Property] public List<string> Heads { get; set; } = [];
	[Property] public SkinnedModelRenderer Head { get; set; }

	[Property] public ZombieClip Idle { get; set; }
	[Property] public List<ZombieClip> Gaits { get; set; } = [];
	[Property] public List<ZombieClip> Attacks { get; set; } = [];
	[Property] public List<ZombieClip> Deaths { get; set; } = [];
	/// <summary>Ways out of the ground, from slow to fast.</summary>
	[Property] public List<ZombieClip> Rises { get; set; } = [];

	[Property] public ZombieFall Fall { get; set; }
	[Property] public ZombieVoice Voice { get; set; } = new();
	[Property] public float Damage { get; set; } = 50;
	[Property] public float AttackRange { get; set; } = 60;
	/// <summary>How far away a victim has to get to be forgotten.</summary>
	[Property] public float ChaseRange { get; set; } = 6000;

	[Sync( SyncFlags.FromHost )] int Body { get; set; } = -1;
	[Sync( SyncFlags.FromHost )] int Face { get; set; } = -1;
	[Sync( SyncFlags.FromHost )] string Clip { get; set; }
	[Sync( SyncFlags.FromHost )] bool Dying { get; set; }

	string _shownClip;
	/// <summary>How many times it was posed. It shows itself after the first few, or it would stand there for a moment before it digs itself out.</summary>
	int _poses;
	const int PosesToShow = 2;
	/// <summary>Whether it has a body to act with.</summary>
	bool _ready;
	bool _loading, _fallen, _rose;
	GameObject _victim;
	Collider _hull;
	ZombieClip _gait, _attack, _rise;
	TimeSince _attackTime;
	TimeUntil _nextAttack, _nextPath, _corpseGone, _risen;
	int _hits;

	internal bool IsRising => _rise is not null && (!_rose || !_risen);

	protected override void OnStart()
	{
		base.OnStart();
		if ( !Networking.IsHost ) return;
		if ( Bodies.Count > 0 ) Body = Game.Random.Int( 0, Bodies.Count - 1 );
		if ( Heads.Count > 0 ) Face = Game.Random.Int( 0, Heads.Count - 1 );
		_gait = Game.Random.FromList( Gaits );
		if ( _gait is not null && Movement.IsValid() ) Movement.WalkSpeed = Movement.RunSpeed = _gait.Speed;
		Burns = IsHound && Game.Random.Float() < HoundRules.Burning;
		// Nobody wants to wait for the slow ones
		_rise = Rises.LastOrDefault();
		Muster();
		Clip = (_rise ?? Idle)?.Name;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Networking.IsHost )
		{
			if ( Dying )
			{
				if ( _corpseGone ) FinishDeath();
			}
			else if ( IsAtWindow ) ActAtWindow();
			else if ( _crosses ) ActCrossing();
			else if ( _attack is null && !IsRising ) Clip = (Movement.IsValid() && Movement.IsMoving ? _gait : IsCrawling ? _gait : Idle ?? _gait)?.Name;
			TendFire();
			MeetDoom();
			Bleed();
			if ( _ready && _rise is not null && !_rose && !Dying ) StartRising();
		}
		Show();
	}

	void StartRising()
	{
		_rose = true;
		_risen = _rise.Duration;
		if ( Movement.IsValid() ) Movement.Stop();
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
		if ( !_ready ) return;
		if ( _shownClip != Clip && Clip is not null && Renderer.Animation.IsValid )
		{
			ShowClip();
			_shownClip = Clip;
			if ( Rises.Exists( x => x.Name == Clip ) ) BeginDigging();
			StartCues();
		}
		UpdateClipTime();
		if ( _poses <= PosesToShow && _shownClip == Clip && ++_poses > PosesToShow )
		{
			Renderer.RenderOptions.Game = true;
			if ( Head.IsValid() ) Head.RenderOptions.Game = true;
		}
		UpdateSound();
		Dig();
		Haunt();
		Wear();
		// Nobody should bump into someone who is still in the ground
		if ( !_hull.IsValid() ) _hull = GetComponentInChildren<CapsuleCollider>( true );
		if ( _hull.IsValid() && !_fallen ) _hull.Enabled = !Rises.Exists( x => x.Name == Clip );
		if ( Dying ) LetGo();
	}

	int _spare;

	/// <summary>What only happens at some places takes turns in two states of the graph.</summary>
	void ShowClip()
	{
		var parameters = Renderer.Animation.Parameters;
		if ( !new[] { Crossings, Tears, CrawlTears, Reaches, Taunts }.Any( x => x.Exists( y => y.Name == Clip ) ) )
		{
			parameters.Set( ClipGraph.State, Clip );
			return;
		}
		_spare = 1 - _spare;
		parameters.Set( ClipGraph.SpareClip( _spare ), Clip );
		parameters.Set( ClipGraph.State, ClipGraph.SpareState( _spare ) );
	}

	/// <summary>Stop being solid. Bullets go through while it falls, and hit the limbs once those are loose.</summary>
	void LetGo()
	{
		if ( _fallen ) return;
		_fallen = true;
		if ( GetComponentInChildren<CapsuleCollider>( true ) is { } hull ) hull.Enabled = false;
		foreach ( var hitboxes in GetComponentsInChildren<ModelHitboxes>() ) hitboxes.Enabled = false;
	}

	async void Dress()
	{
		try
		{
			// It only shows once it can lose limbs, or the first ones after a start would keep theirs
			var gibs = LoadGibs( Bodies[Body] );
			var graph = await ClipGraph.LoadPreparedAsync( AnimationGraph );
			var body = await PreparedModel.LoadAsync( Bodies[Body] );
			var head = Face >= 0 && Face < Heads.Count ? await PreparedModel.LoadAsync( Heads[Face] ) : null;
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

	protected override void Think()
	{
		if ( Dying || !_ready || IsRising || IsAtWindow || _crosses || !Movement.IsValid() ) return;
		if ( _attack is not null )
		{
			Swing();
			return;
		}

		if ( FollowLure() ) return;
		var seen = Hunts ? null : Senses?.FindBestTarget();
		if ( Hunts ) _victim = FindPrey();
		else if ( seen.IsValid() ) _victim = seen;
		else if ( !IsLiveTarget( _victim ) || WorldPosition.Distance( _victim.WorldPosition ) > ChaseRange ) _victim = null;
		// Those on the ground are left alone
		if ( ZombiesMode.IsDown( _victim ) ) _victim = null;
		if ( !_victim.IsValid() )
		{
			base.Think();
			return;
		}
		if ( ActiveSchedule is not null ) EndCurrentSchedule();
		Chase();
	}

	protected override BaseSchedule SelectSchedule() => GetSchedule<WanderSchedule>();

	void Chase()
	{
		bool hasWay = FindWay( _victim.WorldPosition, _victim );
		if ( GoToWindow() ) return;
		if ( InReach( AttackRange ) )
		{
			Movement.Stop();
			TurnTo( _victim );
			if ( !_nextAttack || Attacks.Count == 0 ) return;
			_attack = Game.Random.FromList( IsCrawling && CrawlAttacks.Count > 0 ? CrawlAttacks : Attacks );
			_attackTime = 0;
			_hits = 0;
			Clip = _attack.Name;
			return;
		}
		if ( !_nextPath ) return;
		_nextPath = PathStep;
		if ( hasWay && _aim >= 0 )
		{
			TakeWay();
			return;
		}
		Movement.MoveTo( Movement.ProjectPoint( _victim.WorldPosition ) ?? _victim.WorldPosition, AttackRange * 0.6f, _gait?.Speed ?? 0 );
	}

	/// <summary>Carry on with an attack, hurting the victim when the animation says so.</summary>
	void Swing()
	{
		if ( _victim.IsValid() ) TurnTo( _victim );
		if ( _hits < _attack.Hits.Length && _attackTime >= _attack.Hits[_hits] )
		{
			_hits++;
			if ( IsLiveTarget( _victim ) && InReach( AttackRange + HitMargin ) ) Hurt( _victim );
		}
		if ( _attackTime < _attack.Duration ) return;
		_attack = null;
		// A moment in between lets the same swing start over
		_nextAttack = SwingGap;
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
		if ( direction.Length >= 1 ) WorldRotation = Rotation.Slerp( WorldRotation, Rotation.LookAt( direction ), MathF.Min( 1, Time.Delta * 8 ) );
	}

	protected override void OnDamaging( IDamageable.DamageEvent hit )
	{
		base.OnDamaging( hit );
		_healthBefore = Health;
	}

	protected override void OnDamaged( IDamageable.DamageEvent hit )
	{
		base.OnDamaged( hit );
		TearOff( hit.DamageInfo, hit.AcceptedDamage );
		if ( Health > 0 && !_counted ) ZombiesMode.Current?.Score( this, hit.Instigator, hit.DamageInfo.Tags, false );
		if ( Voice.Pain is not null && _nextPain && !Dying && Health > 0 )
		{
			_nextPain = PainGap;
			CryOut();
		}
		// Turn on whoever did it, unless it was another zombie
		var source = hit.Instigator;
		if ( source.IsValid() && source != GameObject && source.GetComponentInParent<WarZombie>() is null && IsLiveTarget( source ) ) _victim = source;
	}

	protected override bool BeginDeathSequence( IDamageable.DeathEvent death )
	{
		CountKill( death );
		if ( Fall == ZombieFall.Limp || Deaths.Count == 0 )
		{
			Drop();
			return false;
		}
		if ( Burns )
		{
			BurstApart();
			return false;
		}
		var clip = Game.Random.FromList( Deaths );
		EndCurrentSchedule();
		if ( Movement.IsValid() ) Movement.Stop();
		_attack = null;
		Clip = clip.Name;
		_corpseGone = clip.LimpAt + HoundRests;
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

	bool StaysBuried => IsRising && !(Renderer.TryGetBoneTransform( "j_mainroot", out var hips ) && hips.Position.z - WorldPosition.z > Buried);

	// The engine leaves the body itself behind, on every machine
	protected override GameObject CreateRagdoll()
	{
		if ( Fall == ZombieFall.Vanish || !Renderer.IsValid() || !Renderer.Model.IsValid() || StaysBuried ) return null;
		var body = base.CreateRagdoll();
		if ( body.IsValid() )
		{
			body.Tags.Add( PassableTag );
			_corpse = body.GetComponentInChildren<SkinnedModelRenderer>();
			BloodStains.Copy( Renderer, _corpse );
			if ( _fling is { } way ) foreach ( var limb in body.GetComponentsInChildren<Rigidbody>( true ) ) limb.Velocity = way;
		}
		return body;
	}
}
