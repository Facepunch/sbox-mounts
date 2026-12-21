using Sandbox;
using System.Linq;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class GasCan : MatchWeapon
{
	[Property] public float PrepTime { get; set; }
	[Property] public float EndTime { get; set; }
	[Property] public float DrainRate { get; set; }
	[Property] public Rotation Nozzle { get; set; }
	[Property] public float Speed { get; set; }
	[Property] public float Lift { get; set; }
	[Property] public GameObject StreamPrefab { get; set; }
	[Property] public SoundEvent StartSound { get; set; }
	[Property] public SoundEvent EndSound { get; set; }
	[Property] public SoundPointComponent Loop { get; set; }

	public enum Phase : byte { Idle, Raising, Pouring }
	[Sync] Phase phase { get; set; }
	internal bool IsPouring => phase == Phase.Pouring;
	TimeUntil raised;
	float fuel;
	Phase presented;
	[Property] public GameObject SplashPrefab { get; set; }
	[Property] public int ArcSamples { get; set; }
	[Property] public float DripInterval { get; set; }
	[Property] public Vector3 Acceleration { get; set; }
	readonly FluidSplash splash = new();
	FluidArc arc;
	[Property] public GameObject TrailPrefab { get; set; }
	[Property] public PuddleFeeder Pools { get; set; }
	FuelTrail trail;
	Npcs.MountedPawn doused;
	GameObject stream;
	ParticleEffect[] layers;

	public override bool CanPrimaryAttack() => phase == Phase.Idle && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => phase == Phase.Idle && base.CanSecondaryAttack();
	public override void SecondaryAttack() => StrikeMatch( false );

	public override void PrimaryAttack()
	{
		phase = Phase.Raising;
		raised = PrepTime;
		WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "b_attack" );
	}

	protected override void Think()
	{
		if ( phase == Phase.Raising && raised <= 0 ) phase = Phase.Pouring;
		else if ( phase == Phase.Pouring && (!Input.Down( "attack1" ) || !HasPrimaryAmmo()) )
		{
			phase = Phase.Idle;
			WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "end_cut" );
			SetNextFire( EndTime );
		}
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		var active = IsActive ? phase : Phase.Idle;
		if ( active != presented )
		{
			if ( !Application.IsDedicatedServer )
			{
				if ( active == Phase.Raising ) GameObject.PlaySound( StartSound );
				if ( active == Phase.Idle && IsActive ) GameObject.PlaySound( EndSound );
				Loop.Enabled = active == Phase.Pouring;
			}
			if ( active != Phase.Pouring ) StopStream();
			presented = active;
		}
		if ( active == Phase.Pouring ) Pour();
		if ( !Networking.IsHost || active != Phase.Pouring ) return;
		fuel -= DrainRate * Time.Delta;
		if ( fuel < 0 && TakePrimaryAmmo() ) fuel++;
	}

	void Pour()
	{
		var aim = AimRay;
		var rotation = Rotation.From( Rotation.LookAt( aim.Forward ).Angles() + Nozzle.Angles() );
		var position = aim.Position + rotation * Offset;
		var motion = Holder is PlayerController player ? player.Velocity : Vector3.Zero;
		var velocity = FluidPour.Velocity( rotation.Forward, motion, Speed, Lift );
		arc ??= new FluidArc( ArcSamples, position );
		var trace = Scene.Trace.IgnoreGameObjectHierarchy( Holder.GameObject ).WithoutTags( "trigger" );
		var hit = arc.Trace( trace, position, velocity, Acceleration, DripInterval, Time.Delta );
		if ( Networking.IsHost )
		{
			if ( hit.GameObject?.GetComponentInParent<PowerupPickup>() is { } pickup ) pickup.Tainted = true;
			var pawn = hit.GameObject?.GetComponentInParent<Npcs.MountedPawn>();
			if ( pawn.IsValid() && pawn != doused ) pawn.DousedInGas( Attacker );
			doused = pawn;
			Pools.Pour( hit, motion, trail: trail );
			if ( !hit.Hit || hit.Body?.BodyType != PhysicsBodyType.Static ) trail = null;
			else if ( !trail.IsValid() || !trail.Extend( hit.HitPosition, hit.Normal ) )
			{
				var patch = TrailPrefab.Clone( hit.HitPosition, Rotation.FromToRotation( Vector3.Up, hit.Normal ) );
				var segment = patch.GetComponent<FuelTrail>();
				segment.Begin( Attacker, trail );
				trail = segment;
				patch.NetworkSpawn();
			}
		}
		if ( Application.IsDedicatedServer ) return;
		if ( !stream.IsValid() )
		{
			stream = StreamPrefab.Clone( position );
			layers = stream.GetComponentsInChildren<ParticleEffect>().ToArray();
		}
		stream.WorldPosition = position;
		FluidPour.SetVelocity( layers, velocity, 0 );
		splash.Update( SplashPrefab, hit, 100 * Units.InchesPerUnit );
	}

	void StopStream()
	{
		doused = null;
		if ( Pools.IsValid() ) Pools.ReleasePuddle();
		arc = null;
		trail = null;
		splash.Stop();
		if ( !stream.IsValid() ) return;
		foreach ( var emitter in stream.GetComponentsInChildren<ParticleEmitter>() ) emitter.Enabled = false;
		stream.AddComponent<TemporaryEffect>();
		stream = null;
		layers = null;
	}

	protected override void OnHolstered()
	{
		if ( !IsProxy ) phase = Phase.Idle;
		StopStream();
		Loop.Enabled = false;
		presented = Phase.Idle;
		base.OnHolstered();
	}

	protected override void OnDestroy()
	{
		StopStream();
		base.OnDestroy();
	}
}
