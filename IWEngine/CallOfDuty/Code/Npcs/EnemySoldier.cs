using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace CallOfDuty;

/// <summary>
/// A soldier who fights by himself: looks around for enemies, goes to where he last saw one, shoots in bursts, reloads,
/// throws grenades and runs from them. He takes part in matches too, in place of players who aren't there.
/// </summary>
[Title( "Call of Duty Soldier" ), Category( "Call of Duty" ), Icon( "military_tech" )]
public sealed partial class EnemySoldier : BaseNpc
{
	/// <summary>Sandbox lets players go through whatever has this tag, which its cameras use. The rest of the world still stops it.</summary>
	internal const string PassableTag = "camera_entity";
	const float Moving = 20, FullHealth = 100;

	/// <summary>Who he is, see <see cref="SoldierKind.Id"/>.</summary>
	[Property, Sync( SyncFlags.FromHost )] public string Look { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public string GunName { get; set; }
	/// <summary>Turns with him, while the engine turns the rest to where he walks.</summary>
	[Property] public GameObject Turn { get; set; }
	/// <summary>Who he is in a match, or nobody.</summary>
	[Sync( SyncFlags.FromHost )] internal Guid Fighter { get; set; }

	Stance Stance { get => (Stance)SentStance; set => SentStance = (int)value; }
	// Only the engine's own types can be sent to other players
	[Sync( SyncFlags.FromHost )] int SentStance { get; set; }
	[Sync( SyncFlags.FromHost )] bool Aims { get; set; }
	[Sync( SyncFlags.FromHost )] Angles Eyes { get; set; }
	[Sync( SyncFlags.FromHost )] internal float Facing { get; set; }
	/// <summary>Seconds that his reload takes, or 0 when he isn't at it.</summary>
	[Sync( SyncFlags.FromHost )] float Reload { get; set; }

	SoldierFigure _figure;
	string _shown, _held;
	ModelRenderer _gun;
	Vector3 _was, _velocity;
	float _stride;
	bool _dead;
	/// <summary>What he does right now.</summary>
	internal FigureState State { get; private set; }
	internal bool IsGone => _dead;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	internal GunKind Gun => Mount?.GetGun( GunName );
	internal SoldierKind Who => Mount?.Soldiers.FirstOrDefault( x => x.Id == Look );
	/// <summary>Someone behind a gun of a vehicle.</summary>
	bool StandsInSeat => IsSeated && Vehicle.SeatOf( GameObject ) is { Kind: SeatKind.Gunner };
	/// <summary>Where his seat is, which is higher than what the engine thinks of as his feet.</summary>
	Vector3 SeatAt => Vehicle.SeatOf( GameObject )?.WorldPosition ?? WorldPosition;
	internal Vector3 Middle => IsSeated && !StandsInSeat ? SeatAt + Vector3.Up * 16 : WorldPosition + Vector3.Up * (Stance switch { Stance.Prone => 10, Stance.Crouched => 26, _ => 42 });
	internal Vector3 EyesAt => IsSeated && !StandsInSeat ? SeatAt + Vector3.Up * 30 : WorldPosition + Vector3.Up * (Stance switch { Stance.Prone => 11, Stance.Crouched => 40, _ => 60 });

	protected override void OnStart()
	{
		base.OnStart();
		_was = WorldPosition;
		if ( !Networking.IsHost ) return;
		Facing = WorldRotation.Yaw();
		Eyes = new( 0, Facing, 0 );
		Muster();
	}

	/// <summary>How far above him to look for the ground at first, and then above where he last stood, so that he isn't put on top of what he only walks past.</summary>
	const float FirstLift = 62, StepLift = 24, LeastLift = 0.5f, MostRise = 40;
	/// <summary>The noise of a machine gun, which goes on for as long as he shoots.</summary>
	readonly FireLoop _loop = new();
	/// <summary>The height that he last stood at.</summary>
	float? _stood;
	/// <summary>Whether he stood on the ground of the map itself a moment ago.</summary>
	bool _isLevel;

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( Networking.IsHost ) StayAboveGround();
	}

	/// <summary>
	/// The engine's idea of where one can walk is flatter than hilly ground. It would put him below it, from where he
	/// falls out of the map. What moves him goes after his own update, so this is needed once more before he is drawn.
	/// </summary>
	internal void StayAboveGround()
	{
		if ( _dead || !this.IsValid() || IsSeated ) return;
		var at = WorldPosition;
		// What moves him also puts him on top of things above his head at times
		bool leapt = _isLevel && at.z - _stood > MostRise && !IsAirborne && GetComponent<NavMeshAgent>() is not { IsTraversingLink: true };
		float top = _stood is not { } stood ? at.z + FirstLift : leapt ? stood + StepLift : MathF.Max( at.z, stood ) + StepLift;
		var hit = Scene.Trace.Ray( at.WithZ( top ), at.WithZ( leapt ? top - MostRise * 2 : at.z - 4 ) ).WithTag( MapFiller.LevelTag ).Run();
		_isLevel = hit.Hit && !hit.StartedSolid && hit.Normal.z >= 0.5f;
		if ( !_isLevel ) return;
		_stood = hit.HitPosition.z;
		if ( !leapt && hit.HitPosition.z - at.z < LeastLift ) return;
		WorldPosition = hit.HitPosition;
		if ( GetComponent<Rigidbody>() is { } body && body.Velocity.z < 0 ) body.Velocity = body.Velocity.WithZ( 0 );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( _dead || !this.IsValid() ) return;
		if ( Networking.IsHost )
		{
			StayAboveGround();
			if ( IsSeated ) Crew();
			else Fight();
		}
		if ( Application.IsDedicatedServer ) return;
		_loop.Tend( Mount?.Sounds );
		if ( Look is not null && _shown != Look && Who is { } who )
		{
			_shown = Look;
			_ = Dress( who );
		}
		var velocity = (WorldPosition - _was) / MathF.Max( Time.Delta, 0.001f );
		_was = WorldPosition;
		// Someone who gets put somewhere else doesn't run there
		if ( velocity.Length < 1000 ) _velocity = Vector3.Lerp( _velocity, velocity, MathF.Min( 1, Time.Delta * 12 ) );
		var seat = Vehicle.SeatOf( GameObject );
		if ( Turn.IsValid() )
		{
			Turn.WorldRotation = seat.IsValid() ? seat.WorldRotation : Rotation.FromYaw( Facing );
			Turn.LocalPosition = seat.IsValid() ? WorldTransform.PointToLocal( seat.WorldPosition ) : Vector3.Zero;
		}
		float speed = _velocity.WithZ( 0 ).Length;
		State = new() { Stance = Stance, Velocity = _velocity, Moves = speed > Moving, Aims = Aims, Eyes = Eyes, Yaw = Facing, Reload = Reload, ReloadsByRound = Gun?.Weapon.Segmented == true, Seat = Vehicle.PoseIn( seat ) };
		ShowSeated( seat );
		if ( _figure is null ) return;
		_figure.Take( seat.IsValid() ? null : Gun );
		_figure.Update( State );
		Step( speed );
		Carry();
	}

	/// <summary>Nobody can see those inside a tank, and all others have their hands full.</summary>
	void ShowSeated( VehicleSeat seat )
	{
		bool inside = Vehicle.Hides( seat );
		if ( _figure is not null && Renderer.IsValid() && Renderer.Enabled == inside ) Renderer.Enabled = !inside;
		if ( _gun.IsValid() && _gun.Enabled == seat.IsValid() ) _gun.Enabled = !seat.IsValid();
	}

	async Task Dress( SoldierKind who )
	{
		var model = await PreparedModel.LoadAsync( who.ModelPath );
		if ( !this.IsValid() || !Renderer.IsValid() || !model.IsValid() || model.IsError ) return;
		Renderer.UseAnimGraph = true;
		Renderer.Model = model;
		Renderer.Enabled = true;
		// The engine made the ragdoll ready before there was a model
		if ( Renderer.GetComponent<ModelPhysics>( true ) is { } ragdoll ) ragdoll.Model = model;
		_figure = new( Renderer );
	}

	void Carry()
	{
		if ( Gun is { } kind && _held != kind.Id )
		{
			_held = kind.Id;
			_ = Show( kind );
		}
		if ( _gun.IsValid() && _figure.Hand is { } hand ) _gun.WorldTransform = hand;
	}

	async Task Show( GunKind kind )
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
		GunHit.Prepare( kind );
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
		if ( speed < Moving || Mount?.Sounds is not { } sounds ) return;
		_stride += speed * Time.Delta;
		if ( _stride < (speed < WalkSpeed ? WalkStep : RunStep) ) return;
		_stride = 0;
		var hit = Scene.Trace.Ray( WorldPosition + Vector3.Up * 8, WorldPosition + Vector3.Down * 24 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "playerclip" ).Run();
		sounds.PlayOn( speed < WalkSpeed ? "step_walk" : "step_run", MapFiller.GroundOf( hit.GameObject, hit.Surface ), WorldPosition );
	}

	Transform Muzzle => _gun.IsValid() && Gun is { } kind ? _gun.WorldTransform.ToWorld( kind.WorldMuzzle ).WithScale( 1 ) : new Transform( EyesAt + Eyes.ToRotation().Forward * 20, Eyes.ToRotation() );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowShot( Vector3 to, Vector3 normal, GameObject target, bool lands, bool last )
	{
		if ( Application.IsDedicatedServer || Gun is not { } kind ) return;
		Replay.Shoots( GameObject );
		_figure?.Shoot();
		Mount?.Sounds?.Play( last && kind.Weapon["lastShotSound"] is { } end ? end : kind.Weapon["fireSound"], GameObject, Vector3.Up * 50 );
		_loop.Shoot( Mount?.Sounds, kind.Weapon, GameObject );
		var from = Muzzle;
		EffectSystem.PlayOn( Scene, kind.Weapon.WorldFlash, () => this.IsValid() ? Muzzle : null );
		if ( kind.Launches ) return;
		EffectSystem.Shoot( Scene, GunHit.Tracer, from.Position, to );
		GunHit.Whizz( Scene, null, from.Position, to );
		if ( lands ) GunHit.Land( target, null, to, normal, (to - from.Position).Normal, kind.Weapon.IsRifle );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowReload( bool empty )
	{
		if ( Gun is { } kind ) Mount?.Sounds?.Play( (kind.Weapon.Segmented ? kind.Weapon["reloadStartSound"] : empty ? kind.Weapon["reloadEmptySound"] : null) ?? kind.Weapon["reloadSound"], GameObject, Vector3.Up * 45 );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowSwing( bool hits )
	{
		Replay.Strikes( GameObject );
		_figure?.Strike();
		Mount?.Sounds?.Play( hits ? "melee_hit" : "melee_swing_large", GameObject, Vector3.Up * 50 );
	}

	SoundHandle _voice;

	/// <summary>Say something of what the soldiers of his country can.</summary>
	/// <param name="what">Such as "pain" or "enemysighted".</param>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void Say( string what )
	{
		if ( Who is not { } who || Mount?.Sounds is not { } sounds ) return;
		_voice?.Stop();
		_voice = sounds.Play( sounds.AnyOf( $"generic_{what}_{who.Nation}_" ), GameObject, Vector3.Up * 60 );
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
		if ( source.IsValid() && source != GameObject && IsEnemy( source ) ) Notice( source );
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
		Match.Current?.Lost( this, death.Instigator, death.DamageInfo );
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
		Replay.Falls( GameObject, lies ? null : FallenSoldier.Begin( body, _figure, at, yaw ) );
		return body;
	}
}
