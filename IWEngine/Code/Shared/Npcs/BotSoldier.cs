using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace IWEngine;

/// <summary>
/// A soldier who fights by himself: looks around for enemies, goes to where he last saw one, shoots in bursts, reloads,
/// throws grenades and runs from them. He takes part in matches too, in place of players who aren't there.
/// </summary>
public abstract partial class BotSoldier : BaseNpc, IBlastTarget
{
	internal const string PassableTag = FallenSoldier.PassableTag;
	const float Moving = 20, FullHealth = 100;

	/// <summary>Who he is, see <see cref="ISoldier.Id"/>.</summary>
	[Property, Sync( SyncFlags.FromHost )] public string Look { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public string GunName { get; set; }
	/// <summary>Turns with him, while the engine turns the rest to where he walks.</summary>
	[Property] public GameObject Turn { get; set; }
	/// <summary>Who he is in a match, or nobody.</summary>
	[Sync( SyncFlags.FromHost )] internal Guid Fighter { get; set; }

	private protected Stance Stance { get => (Stance)SentStance; set => SentStance = (int)value; }
	// Only the engine's own types can be sent to other players
	[Sync( SyncFlags.FromHost )] int SentStance { get; set; }
	[Sync( SyncFlags.FromHost )] private protected bool Aims { get; set; }
	[Sync( SyncFlags.FromHost )] private protected Angles Eyes { get; set; }
	/// <summary>Which way he leans, below zero for left.</summary>
	[Sync( SyncFlags.FromHost )] int Leans { get; set; }
	float _lean;
	[Sync( SyncFlags.FromHost )] internal float Facing { get; set; }
	/// <summary>Seconds that his reload takes, or 0 when he isn't at it.</summary>
	[Sync( SyncFlags.FromHost )] private protected float Reload { get; set; }

	SoldierFigure _figure;
	string _shown, _held;
	ModelRenderer _gun;
	Vector3 _was;
	private protected Vector3 _velocity;
	float _stride;
	bool _dead;
	/// <summary>What he does right now.</summary>
	internal FigureState State { get; private set; }
	internal bool IsGone => _dead;

	internal abstract IWMount Host { get; }
	internal abstract IGunInfo Info { get; }
	internal abstract ISoldier Self { get; }
	/// <summary>The match that he's in, or null.</summary>
	IMatch Playing => Host?.Match is { IsOn: true } match ? match : null;

	internal virtual Vector3 Middle => WorldPosition + Vector3.Up * MiddleOf( Stance );
	Vector3? IBlastTarget.Middle => Middle;
	internal static float MiddleOf( Stance stance ) => stance switch { Stance.Prone => 10, Stance.Crouched => 26, _ => 42 };
	internal virtual Vector3 EyesAt => EyesWhen( _lean );
	Vector3 EyesWhen( float lean ) => WorldPosition + Vector3.Up * (Stance switch { Stance.Prone => 11, Stance.Crouched => 40, _ => 60 }) + PlayerMove.LeanShift( Eyes.yaw, lean );

	protected override void OnStart()
	{
		base.OnStart();
		_was = WorldPosition;
		if ( !Networking.IsHost ) return;
		Facing = WorldRotation.Yaw();
		Eyes = new( 0, Facing, 0 );
		Muster();
	}

	readonly Footing _feet = new();

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( Networking.IsHost ) StayAboveGround();
	}

	/// <summary>
	/// Keep him from sinking into it. What moves him goes after his own update, so this is needed once more before he is drawn.
	/// </summary>
	internal void StayAboveGround()
	{
		if ( !_dead && this.IsValid() && !IsSeated ) _feet.Keep( this, IsAirborne );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( _dead || !this.IsValid() ) return;
		_lean = _lean.Approach( IsSeated ? 0 : Leans * PlayerMove.MostLean, PlayerMove.LeanSpeed * Time.Delta );
		if ( Networking.IsHost )
		{
			StayAboveGround();
			if ( IsSeated ) Crew();
			else Fight();
		}
		if ( Application.IsDedicatedServer ) return;
		if ( Look is not null && _shown != Look && Self is { } who )
		{
			_shown = Look;
			_ = Dress( who );
		}
		var velocity = (WorldPosition - _was) / MathF.Max( Time.Delta, 0.001f );
		_was = WorldPosition;
		// Someone who gets put somewhere else doesn't run there
		if ( velocity.Length < 1000 ) _velocity = Vector3.Lerp( _velocity, velocity, MathF.Min( 1, Time.Delta * 12 ) );
		Tend();
		var seat = Seat;
		if ( Turn.IsValid() )
		{
			Turn.WorldRotation = seat.IsValid() ? seat.WorldRotation : Rotation.FromYaw( Facing );
			Turn.LocalPosition = seat.IsValid() ? WorldTransform.PointToLocal( seat.WorldPosition ) : Vector3.Zero;
		}
		float speed = _velocity.WithZ( 0 ).Length;
		State = new() { Vault = TendCrossing(), Sprints = speed > SprintsFrom, Stance = Stance, Velocity = _velocity, Moves = speed > Moving, Aims = Aims, Eyes = Eyes, Lean = PlayerMove.LeanShare( _lean ), Yaw = Facing, Reload = Reload, ReloadsByRound = Info?.Numbers.Segmented == true, Seat = SeatPose };
		ShowSeated( seat );
		if ( _figure is null ) return;
		_figure.Take( seat.IsValid() ? null : Info );
		_figure.Update( State );
		Step( speed );
		Carry();
	}

	/// <summary>Nobody can see those inside a tank, and all others have their hands full.</summary>
	void ShowSeated( GameObject seat )
	{
		bool inside = IsInside;
		if ( _figure is not null && Renderer.IsValid() && Renderer.Enabled == inside ) Renderer.Enabled = !inside;
		if ( _gun.IsValid() && _gun.Enabled == seat.IsValid() ) _gun.Enabled = !seat.IsValid();
	}

	async Task Dress( ISoldier who )
	{
		var model = await PreparedModel.LoadAsync( who.ModelPath );
		if ( !this.IsValid() || !Renderer.IsValid() || !model.IsValid() || model.IsError ) return;
		Renderer.UseAnimGraph = true;
		Renderer.Model = model;
		Renderer.Enabled = true;
		// The engine made the ragdoll ready before there was a model
		if ( Renderer.GetComponent<ModelPhysics>( true ) is { } ragdoll ) ragdoll.Model = model;
		_figure = new( Host, Renderer );
	}

	void Carry()
	{
		if ( Info is { } kind && _held != kind.Id )
		{
			_held = kind.Id;
			_ = Show( kind );
		}
		if ( _gun.IsValid() && _figure.Hand is { } hand ) _gun.WorldTransform = hand;
	}

	async Task Show( IGunInfo kind )
	{
		var model = await kind.LoadWorldAsync();
		if ( !this.IsValid() || _held != kind.Id || !model.IsValid() || model.IsError ) return;
		if ( !_gun.IsValid() )
		{
			var place = new GameObject( Turn, true, "Gun" );
			place.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			_gun = place.AddComponent<ModelRenderer>();
		}
		_gun.Model = model;
		Prepare();
	}

	protected override void OnPreRender()
	{
		base.OnPreRender();
		if ( _gun.IsValid() && _figure?.Hand is { } hand ) _gun.WorldTransform = hand;
	}

	/// <summary>Like with players, one sound for every step.</summary>
	void Step( float speed )
	{
		const float RunStep = 62, WalkStep = 44, WalkSpeed = 110;
		if ( speed < Moving || Host is not { } game ) return;
		_stride += speed * Time.Delta;
		if ( _stride < (speed < WalkSpeed ? WalkStep : RunStep) ) return;
		_stride = 0;
		var hit = Scene.Trace.Ray( WorldPosition + Vector3.Up * 8, WorldPosition + Vector3.Down * 24 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "playerclip" ).Run();
		HearStep( speed < WalkSpeed, speed, game.GroundOf( hit.GameObject, hit.Surface ) );
	}

	Transform Muzzle => _gun.IsValid() && Info is { } kind ? _gun.WorldTransform.ToWorld( kind.WorldMuzzle ).WithScale( 1 ) : new Transform( EyesAt + Eyes.ToRotation().Forward * 20, Eyes.ToRotation() );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowShot( Vector3 to, Vector3 normal, GameObject target, Surface surface, bool lands, bool last, bool head )
	{
		if ( Application.IsDedicatedServer || Info is not { } kind ) return;
		Replay.Shoots( GameObject );
		if ( !IsQuiet ) Ping();
		_figure?.Shoot();
		Host.Speaker?.Play( ShotSound( last ), GameObject, Vector3.Up * 50 );
		HearShot();
		var from = Muzzle;
		EffectSystem.PlayOn( Host, Scene, kind.WorldFlash, () => this.IsValid() ? Muzzle : null );
		if ( kind.Launches ) return;
		if ( NextTracer() is { } look ) EffectSystem.Shoot( Host, Scene, look, from.Position, to );
		Whizz( from.Position, to );
		if ( lands ) Land( target, surface, to, normal, (to - from.Position).Normal, head, true );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowPellet( Vector3 to, Vector3 normal, GameObject target, Surface surface )
	{
		if ( !Application.IsDedicatedServer && Info is not null ) Land( target, surface, to, normal, (to - Muzzle.Position).Normal, false, false );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowReload( bool empty )
	{
		if ( Info is not null ) Host.Speaker?.Play( ReloadSound( empty ), GameObject, Vector3.Up * 45 );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowSwing( bool hits )
	{
		Replay.Strikes( GameObject );
		_figure?.Strike();
		Host?.Speaker?.Play( SwingSound( hits ), GameObject, Vector3.Up * 50 );
	}

	SoundHandle _voice;

	/// <summary>Say something of what the soldiers of his country can.</summary>
	/// <param name="what">Such as "pain" or "enemysighted".</param>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void Say( string what )
	{
		if ( Self is not { } who || Host?.Speaker is not { } sounds ) return;
		if ( LineOf( what, who.Nation ) is not { } line ) return;
		_voice?.Stop();
		_voice = sounds.Play( line, GameObject, Vector3.Up * 60 );
	}

	protected override void OnDamaged( IDamageable.DamageEvent hit )
	{
		base.OnDamaged( hit );
		if ( Health > 0 && _nextPain )
		{
			_nextPain = 1.2f;
			Say( "pain" );
		}
		var source = hit.Instigator;
		if ( source.IsValid() && source.Root != GameObject && IsEnemy( source.Root ) ) Notice( source.Root );
	}

	TimeUntil _nextPain;

	/// <summary>Things that hit him can throw him down for a while, and then he looks just like a dead one.</summary>
	bool IsDown => IsAirborne || Renderer.IsValid() && Renderer.GetComponent<ModelPhysics>() is { Enabled: true };

	protected override bool BeginDeathSequence( IDamageable.DeathEvent death )
	{
		if ( _dead ) return false;
		_dead = true;
		Say( "death" );
		Fall();
		Host?.Match?.Lost( this, death.Instigator, death.DamageInfo );
		return false;
	}

	/// <summary>Stop being solid, and let go of the gun.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Fall()
	{
		_dead = true;
		if ( GetComponentInChildren<CapsuleCollider>( true ) is { } hull ) hull.Enabled = false;
		if ( _gun.IsValid() ) _gun.GameObject.Destroy();
	}

	// The engine leaves the body itself behind, on every machine
	protected override GameObject CreateRagdoll()
	{
		if ( !Renderer.IsValid() || !Renderer.Model.IsValid() ) return null;
		// Someone who lies on the ground already just goes limp
		bool lies = IsDown;
		var (at, yaw) = (WorldPosition, Facing);
		var body = base.CreateRagdoll();
		if ( !body.IsValid() ) return body;
		body.Tags.Add( PassableTag );
		Replay.Falls( GameObject, lies ? null : FallenSoldier.Begin( Host, body, _figure, at, yaw ) );
		return body;
	}

	// What each game has its own of

	/// <summary>Whoever is faster than this sprints.</summary>
	private protected virtual float SprintsFrom => float.MaxValue;
	/// <summary>How much faster someone is who sprints, and how long reloads and shots take, next to what's usual.</summary>
	private protected virtual float SprintScale => 1;
	private protected virtual float ReloadScale => 1;
	private protected virtual float ShotScale => 1;
	/// <summary>How fast he goes while he aims, next to otherwise.</summary>
	private protected virtual float AimScale => 0.6f;
	/// <summary>His gun has to stand on something.</summary>
	private protected virtual bool StaysLow => false;
	/// <summary>He looks around corners.</summary>
	private protected virtual bool CanLean => false;
	/// <summary>He only hits those who are right in front of him.</summary>
	private protected virtual bool FightsUpClose => false;
	/// <summary>Nobody hears his gun.</summary>
	private protected virtual bool IsQuiet => false;
	private protected abstract string HeadTag { get; }
	private protected abstract string MeleeTag { get; }

	private protected abstract string ShotSound( bool last );
	private protected abstract string ReloadSound( bool empty );
	private protected abstract string SwingSound( bool hits );
	private protected abstract string LineOf( string what, string nation );
	private protected abstract void HearStep( bool walks, float speed, string ground );

	/// <summary>Where he sits, if that's in something of the game.</summary>
	private protected virtual GameObject Seat => null;
	private protected virtual Pose? SeatPose => null;
	/// <summary>Nobody can see who sits there.</summary>
	private protected virtual bool IsInside => false;
	/// <summary>What he does while he sits.</summary>
	private protected virtual void Crew() => Fight();
	/// <summary>Where to shoot someone who sits in something, or null for all others.</summary>
	private protected virtual Vector3? SeatedChestOf( GameObject other ) => null;
	/// <summary>Someone with all that they sit in.</summary>
	private protected virtual GameObject WholeOf( GameObject person ) => person;
	/// <summary>Nothing that he has would hurt them.</summary>
	private protected virtual bool IsSafeFrom( GameObject other ) => false;
	/// <summary>Where to get out of the way of something, or null when nothing comes.</summary>
	private protected virtual Vector3? Dodge() => null;
	/// <summary>Whether he's on his way to something else than a fight.</summary>
	private protected virtual bool HasErrand() => false;

	/// <summary>What's left to do for his gun, in every frame and with every shot.</summary>
	private protected virtual void Tend() { }
	private protected virtual void HearShot() { }

	/// <summary>Read what his gun does where it hits.</summary>
	private protected abstract void Prepare();
	/// <summary>Everyone's map shows where he is.</summary>
	private protected virtual void Ping() { }
	/// <summary>What the next bullet looks like on its way, or null.</summary>
	private protected abstract GunTracer NextTracer();
	private protected abstract void Whizz( Vector3 from, Vector3 to );
	/// <param name="first">It's the one that the shot is shown with.</param>
	private protected abstract void Land( GameObject target, Surface surface, Vector3 at, Vector3 normal, Vector3 way, bool head, bool first );

	/// <summary>How many grenades he has, and how many that don't kill.</summary>
	private protected abstract (int Frags, int Specials) CountGrenades();
	private protected abstract IGunInfo GrenadeOf( bool frag );
	private protected abstract void Throw( IGunInfo grenade, Vector3 from, Vector3 velocity );
	/// <summary>What he shouts then.</summary>
	private protected virtual string ThrowLine( IGunInfo grenade ) => "grenadeattack";
	/// <summary>The grenades around that he should run from.</summary>
	private protected abstract IEnumerable<(Vector3 At, GameObject Attacker)> Dangers();

	/// <summary>What a bullet does to one of those that it hits.</summary>
	private protected readonly record struct BulletHit( SceneTraceResult Trace, float Damage, bool Head, float Push );
	/// <summary>Everything on the way of a bullet. The last one may have hit nothing.</summary>
	private protected abstract IEnumerable<BulletHit> Follow( Ray ray );
	private protected SceneTrace BulletTrace( Vector3 from, Vector3 to ) => Scene.Trace.Ray( from, to ).IgnoreGameObjectHierarchy( GameObject ).UseHitboxes().WithCollisionRules( "bullet" ).WithoutTags( "playercontroller", "trigger", "playerclip", "projectile" );
	/// <summary>Shoot something that flies.</summary>
	private protected abstract void Launch( Ray ray );
}
