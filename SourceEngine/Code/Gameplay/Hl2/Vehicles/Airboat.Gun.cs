using System;

namespace Source1.Hl2;

public sealed partial class Airboat
{
	protected override WeaponMount Gun { get; } = new( "Weapon", new( 31.8f, -30, 39.16f ), 35.1f, 4096, new( -60, 10 ), new( -165, 75 ) );
	static readonly TagSet Pulse = new( [DamageTags.Bullet, "airboat"] );

	[Sync( SyncFlags.FromHost )] bool Firing { get; set; }
	float _ammo = 100;
	float _shotTime;
	TimeUntil _heavyShot;

	protected override void UpdateWeapon( PlayerController driver, bool clamped )
	{
		Firing = Running && Held( Controls.Fire ) && (_ammo >= 1 || (Firing && _ammo > 0));
		if ( !Firing )
		{
			_shotTime = 0;
			_ammo = MathF.Min( 100, _ammo + 15 * Time.Delta );
			return;
		}

		// Source discharges a third of a unit each 15 ms command. Sandbox has a different fixed step.
		_shotTime -= Time.Delta;
		var (start, aimRotation) = GetMuzzle();
		while ( _shotTime < 0 && _ammo > 0 )
		{
			_shotTime += 0.015f;
			_ammo = MathF.Max( 0, _ammo - 1f / 3 );
			var heavy = _heavyShot <= 0;
			if ( heavy ) _heavyShot = 0.2f;
			for ( int i = 0; i < (heavy ? 1 : 2); i++ )
			{
				var ray = heavy ? aimRotation.Forward : aimRotation * (Vector3.Forward + Vector3.Random.WithX( 0 ) * 0.04362f).Normal;
				var hit = TraceShot( start, ray, Gun.Range );
				var impulse = BulletImpulse( 10, 600 ) * (heavy ? 1000 : 1);
				BaseCombatWeapon.ShootBullet( hit, 10, impulse, driver.GameObject, GameObject, Pulse );
				ShowPulse( new( hit.EndPosition, hit.Hit, hit.Normal, hit.GameObject, hit.Surface, start ), heavy, i == 0 );
			}
		}
	}

	[Rpc.Broadcast( NetFlags.Unreliable | NetFlags.HostOnly )]
	void ShowPulse( BaseCombatWeapon.ShotEffect shot, bool heavy, bool tracer )
	{
		if ( Application.IsDedicatedServer ) return;
		BaseCombatWeapon.ImpactEffect( shot, (shot.HitPosition - shot.Origin.Value).Normal );
		if ( !tracer ) return;
		if ( heavy ) PlaySound( "Airboat.FireGunHeavy", Gun.Pivot );
		var muzzle = Renderer.GetAttachmentObject( "muzzle" );
		if ( muzzle.IsValid() ) WeaponEffects.MuzzleFlash( "AR2", muzzle, false, "hl2" );
		var start = muzzle.IsValid() ? muzzle.WorldPosition : shot.Origin.Value;
		WeaponEffects.DrawTracer( Scene, "AR2", start, shot.HitPosition, "hl2" );
	}

	void AnimateGun()
	{
		// The three yaw keys are right, straight, left. Straight is the middle key of an asymmetric range.
		var yaw = GunAngles.y;
		Animation.SetPoseParameter( "vehicle_weapon_yaw", -45 + yaw * (yaw < 0 ? 120f / 165 : 120f / 75) );
		Animation.SetPoseParameter( "vehicle_weapon_pitch", GunAngles.x );
	}
}
