using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class Flamethrower : Weapon
{
	[Property] public GameObject Projectile { get; set; }
	[Property] public Vector3 Offset { get; set; }
	[Property] public float PrepTime { get; set; }
	[Property] public float FireTime { get; set; }
	[Property] public float EndTime { get; set; }
	[Property] public float Variation { get; set; }
	[Property] public float Drain { get; set; }
	[Property] public SoundEvent StartSound { get; set; }
	[Property] public SoundEvent EndSound { get; set; }
	[Property] public SoundPointComponent Loop { get; set; }

	[Sync] bool Streaming { get; set; }
	TimeUntil? animationEnd;
	float remainder;
	bool audible;
	SoundHandle intro;

	public override bool CanPrimaryAttack() => animationEnd is null && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => false;

	public override void PrimaryAttack()
	{
		animationEnd = PrepTime;
		WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "b_attack" );
		PostWeaponEvent( WeaponEvents.Attack );
	}

	protected override void Think()
	{
		if ( animationEnd is not { } end || end > 0 ) return;
		if ( Streaming && (!HasPrimaryAmmo() || !Input.Down( "attack1" )) )
		{
			Streaming = false;
			animationEnd = null;
			WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "end_cut" );
			SetNextFire( EndTime );
			return;
		}
		Streaming = true;
		float extra = Game.Random.Float( 0, Variation );
		WeaponModel?.Renderer?.Animation.Parameters.TrySet( "fire_speed_extra", extra );
		WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "stream_shot" );
		animationEnd = FireTweenDuration + FireTime / (1 + extra);
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		bool active = IsActive && Streaming;
		if ( !Application.IsDedicatedServer )
		{
			if ( active != audible )
			{
				if ( active ) intro = GameObject.PlaySound( StartSound );
				else if ( IsActive ) GameObject.PlaySound( EndSound );
				audible = active;
			}
			Loop.Enabled = active && intro is not { IsPlaying: true };
		}
		if ( !Networking.IsHost || !active ) return;
		remainder -= Drain * Time.Delta;
		if ( remainder >= 0 || !TakePrimaryAmmo() ) return;
		remainder++;
		var aim = AimRay;
		var rotation = Rotation.LookAt( aim.Forward );
		var flame = Projectile.Clone( aim.Position + rotation * Offset, rotation );
		flame.GetComponent<FlameProjectile>().Launch( Attacker, (Holder as PlayerController)?.Velocity ?? Vector3.Zero );
		flame.NetworkSpawn();
	}

	protected override void OnHolstered()
	{
		if ( !IsProxy ) Streaming = false;
		animationEnd = null;
		base.OnHolstered();
	}
}
