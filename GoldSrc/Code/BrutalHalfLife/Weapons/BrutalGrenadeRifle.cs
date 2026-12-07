using GoldSrc.HalfLife;

namespace GoldSrc.BrutalHalfLife;

[Hide]
public abstract class BrutalGrenadeRifle : BrutalFirearm
{
	TimeUntil _nextLaunch;

	internal abstract string LaunchSequence { get; }

	internal override void Configure()
	{
		SecondaryDelay = 0.5f;
		SecondaryAutomatic = true;
	}

	internal override void BindAmmoTypes()
	{
		base.BindAmmoTypes();
		SecondaryAmmoType ??= GameResource.Load<BaseAmmoResource>( $"mount://bhl/{ClassicRifle.GrenadeAmmoPath}" );
	}

	protected bool IsSubmerged => Owner.IsValid() && WaterBody.Find( Scene, Owner.EyePosition ).IsValid();

	public override void SecondaryAttack()
	{
		SetNextFire( SecondaryDelay );
		LaunchGrenade();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void LaunchGrenade()
	{
		if ( !IsActive || !Owner.IsValid() || _nextLaunch > 0 || IsSubmerged ) return;
		if ( !TakeSecondaryAmmo() ) return;

		var launch = OffsetLaunchRay( new Vector3( 16, 0, 5 ) );
		NpcProjectile.Fire<ContactGrenade>( Owner.GameObject, "mount://bhl/bhl_v3/models/grenade.mdl.vmdl", 100,
			null, launch.Position, launch.Forward, 1150, grenade => grenade.EffectsMount = ContentMount );
		_nextLaunch = SecondaryDelay;
		ShowLaunch( LaunchSequence );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowLaunch( string sequence )
	{
		ViewModel?.GetComponent<StudioWeaponView>()?.Play( sequence, idleAfter: 5 );
		PlaySample( "weapons/glauncher.wav" );
		PostWeaponEvent( WeaponEvents.Attack );
	}
}
