using System;

namespace Source1.Hl2;

public sealed partial class Buggy
{
	static readonly TagSet Gauss = new( ["shock", "gauss"] );
	protected override WeaponMount Gun { get; } = new( "tau_cannon", new( 17.25f, -16.92f, 49.67f ), 12.6f, 32768, new( -20, 20 ), new( -90, 90 ) );

	protected override Vector2 MoveGun( Vector2 current, Vector2 target )
	{
		var step = 8 * Time.Delta / 0.015f;
		return new( current.x.Approach( target.x, step ), current.y.Approach( target.y, step ) );
	}

	[Sync( SyncFlags.FromHost )] bool Charging { get; set; }
	TimeSince _chargeTime;
	TimeUntil _nextShot;
	float _spinAngle;

	protected override void UpdateWeapon( PlayerController driver, bool clamped )
	{
		if ( !Running )
		{
			Charging = false;
			return;
		}

		if ( _nextShot > 0 ) return;
		if ( Charging && (!Held( Controls.Charge ) || Held( Controls.Fire )) )
		{
			Fire( driver, MathF.Min( _chargeTime / 3, 1 ) );
			Charging = false;
		}
		else if ( Held( Controls.Fire ) && !clamped )
		{
			Fire( driver, null );
		}
		else if ( Held( Controls.Charge ) && !Charging )
		{
			Charging = true;
			_chargeTime = 0;
		}
	}

	void Fire( PlayerController driver, float? charge )
	{
		var charged = charge.HasValue;
		_nextShot = charged ? 0.5f : 0.2f;
		var (start, direction) = GetMuzzle();
		var ray = charged ? direction.Forward : direction * (Vector3.Forward + Vector3.Random.WithX( 0 ) * 0.00873f).Normal;
		var hit = TraceShot( start, ray, Gun.Range );
		var damage = 15 + 235 * charge.GetValueOrDefault();
		var force = BulletImpulse( 650, 8000 ) * (1 + charge.GetValueOrDefault() * 4);
		BaseCombatWeapon.ShootBullet( hit, damage, force, driver.GameObject, GameObject, Gauss );
		ShowShot( new( hit.EndPosition, hit.Hit, hit.Normal, hit.GameObject, hit.Surface, start ), charged );

		if ( !charged ) return;
		Body.ApplyImpulseAt( start, -ray * (damage * 500) );
		if ( !hit.Hit || !hit.HasTag( "world" ) ) return;

		// A charged shot can burst through a thin wall. Trace back to the far face.
		var exit = TraceShot( hit.EndPosition + ray * 48, -ray, 48 );
		if ( exit.Hit && !exit.StartedSolid && exit.Normal.Dot( ray ) > 0 )
			NpcBlast.RadiusDamage( Scene, exit.EndPosition + exit.Normal, 200, damage, driver.GameObject, ["shock"], GameObject, true );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowShot( BaseCombatWeapon.ShotEffect shot, bool charged )
	{
		if ( Application.IsDedicatedServer ) return;
		PlaySound( charged ? "PropJeep.FireChargedCannon" : "PropJeep.FireCannon", Gun.Pivot );
		var muzzle = Renderer.GetAttachmentObject( "Muzzle" );
		if ( muzzle.IsValid() )
			NoisyBeam.Create( "sprites/laserbeam", muzzle, shot.HitPosition, charged ? 3 : 1, 0.5f, new Color( 1, 0.55f, 0.16f ), 0.1f, "hl2" );
		if ( shot.Hit ) WeaponEffects.GaussImpact( shot.HitPosition, shot.Normal, "hl2" );
	}

	void AnimateCannon()
	{
		Animation.SetPoseParameter( "vehicle_weapon_yaw", -GunAngles.y );
		Animation.SetPoseParameter( "vehicle_weapon_pitch", -GunAngles.x );
		if ( Charging ) _spinAngle = Angles.NormalizeAngle( _spinAngle + 900 * Time.Delta );
		Animation.SetPoseParameter( "gun_spin", _spinAngle );
	}
}
