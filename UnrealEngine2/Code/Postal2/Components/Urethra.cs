using Sandbox;
using System.Linq;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class Urethra : Weapon
{
	[Property] public float PrepareTime { get; set; }
	[Property] public float CycleTime { get; set; }
	[Property] public float EndTime { get; set; }
	[Property] public float DrainRate { get; set; }
	[Property] public float RechargeRate { get; set; }
	[Property] public float Height { get; set; }
	[Property] public float Speed { get; set; }
	[Property] public float Lift { get; set; }
	[Property] public float Variance { get; set; }
	[Property] public GameObject StreamPrefab { get; set; }
	[Property] public GameObject SplashPrefab { get; set; }
	[Property] public int ArcSamples { get; set; }
	[Property] public float Quantity { get; set; }
	[Property] public Vector3 Acceleration { get; set; }
	[Property] public float DripInterval { get; set; }
	[Property] public GameObject SteamPrefab { get; set; }
	[Property] public PuddleFeeder Pools { get; set; }
	Steam steam;
	FluidArc arc;
	Npcs.MountedPawn splashed;
	readonly FluidSplash splash = new();

	[Property] public SoundEvent StartSound { get; set; }
	[Property] public SoundEvent EndSound { get; set; }
	[Property] public SoundPointComponent Loop { get; set; }

	[Sync] bool streaming { get; set; }
	TimeUntil? transition;
	float remainder;
	GameObject stream;
	ParticleEffect[] layers;
	SoundHandle intro;

	public override bool CanPrimaryAttack() => transition is null && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => false;

	public override void PrimaryAttack()
	{
		transition = PrepareTime;
		WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "b_attack" );
		PostWeaponEvent( WeaponEvents.Attack );
	}

	protected override void Think()
	{
		if ( transition is not { } remaining || remaining > 0 ) return;
		if ( streaming && (!Input.Down( "attack1" ) || !HasPrimaryAmmo()) )
		{
			streaming = false;
			transition = null;
			SetNextFire( EndTime );
			WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "end_cut" );
			return;
		}
		streaming = true;
		transition = CycleTime;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		bool active = IsActive && streaming;
		if ( active ) UpdateStream();
		else if ( arc is not null )
		{
			StopStream();
			if ( IsActive && !Application.IsDedicatedServer ) GameObject.PlaySound( EndSound );
		}
		if ( !Networking.IsHost || !IsHeld ) return;
		remainder += Time.Delta * (active ? -DrainRate : RechargeRate);
		if ( active && remainder < 0 && TakePrimaryAmmo() ) remainder++;
		else if ( !active && remainder > 1 )
		{
			remainder--;
			Inventory.GiveAmmo( PrimaryAmmoType, 1 );
		}
	}

	protected override void OnFixedUpdate()
	{
		base.OnFixedUpdate();
		if ( Networking.IsHost && IsActive && streaming && splashed.IsValid() && splashed.Burning.IsValid() )
			splashed.Burning.Cool( (int)(0.05f * Quantity) );
	}

	void UpdateStream()
	{
		var aim = AimRay;
		var motion = Holder is PlayerController player ? player.Velocity : Vector3.Zero;
		var velocity = FluidPour.Velocity( aim.Forward, motion, Speed, Lift );
		var start = HolderCenter;
		arc ??= new FluidArc( ArcSamples, start );
		var trace = Scene.Trace.IgnoreGameObjectHierarchy( Holder.GameObject ).WithoutTags( "trigger" );
		var hit = arc.Trace( trace, start, velocity, Acceleration, DripInterval, Time.Delta );
		if ( Networking.IsHost )
		{
			if ( hit.GameObject?.GetComponentInParent<PowerupPickup>() is { } pickup ) pickup.Tainted = true;
			var pawn = hit.GameObject?.GetComponentInParent<Npcs.MountedPawn>();
			if ( pawn.IsValid() && pawn != splashed ) pawn.Splashed( Attacker );
			splashed = pawn;

			bool burning = pawn.IsValid() && pawn.Burning.IsValid() || (hit.Hit && HitsFire( hit.HitPosition ));
			Pools.Pour( hit, motion, burning );
			if ( burning )
			{
				if ( !steam.IsValid() || steam.Finishing )
				{
					steam = SteamPrefab.Clone( hit.HitPosition ).GetComponent<Steam>();
					steam.Refresh( hit.HitPosition );
					steam.GameObject.NetworkSpawn();
				}
				else steam.Refresh( hit.HitPosition );
			}
		}
		if ( Application.IsDedicatedServer ) return;
		var up = Rotation.LookAt( aim.Forward ).Up;
		float pitchScale = System.MathF.Max( 0.1f, up.z );
		var position = aim.Position + new Vector3( up.x * pitchScale, up.y * pitchScale, up.z ) * Height;
		if ( !stream.IsValid() )
		{
			stream = StreamPrefab.Clone( position );
			layers = stream.GetComponentsInChildren<ParticleEffect>().ToArray();
			intro = GameObject.PlaySound( StartSound );
		}
		Loop.Enabled = intro is not { IsPlaying: true };
		stream.WorldPosition = position;
		FluidPour.SetVelocity( layers, velocity, Variance );
		splash.Update( SplashPrefab, hit, 40 * Units.InchesPerUnit );
	}

	bool HitsFire( Vector3 point )
	{
		foreach ( var trail in Scene.GetAllComponents<FuelTrail>() )
			if ( trail.Cool( point, 10 * Quantity * Time.Delta ) ) return true;
		foreach ( var puddle in Scene.GetAllComponents<GroundFire>() )
			if ( puddle.ContainsFire( point ) ) return true;
		return false;
	}

	void StopStream()
	{
		if ( Pools.IsValid() ) Pools.ReleasePuddle();
		arc = null;
		splashed = null;
		if ( !stream.IsValid() ) return;
		foreach ( var emitter in stream.GetComponentsInChildren<ParticleEmitter>() ) emitter.Enabled = false;
		stream.AddComponent<TemporaryEffect>();
		splash.Stop();
		stream = null;
		layers = null;
		Loop.Enabled = false;
	}

	protected override void OnHolstered()
	{
		if ( !IsProxy ) streaming = false;
		transition = null;
		StopStream();
		base.OnHolstered();
	}

	protected override void OnDestroy()
	{
		StopStream();
		base.OnDestroy();
	}
}
