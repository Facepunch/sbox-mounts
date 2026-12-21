using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class ThrownSledge : ThrownMeleeWeapon
{
	protected override void OnImpact( SceneTraceResult hit, bool blocked, Vector3 normal )
	{
		bool hitActor = !blocked && hit.GameObject.GetComponentInParent<IDamageable>() is not null;
		bool glancing = !hitActor && System.MathF.Abs( normal.z ) < 0.5f && System.MathF.Abs( Vector3.Dot( velocity.Normal, normal ) ) < 0.4f;
		if ( glancing )
		{
			PlayImpact( hit.HitPosition, normal, true, false, bounceSound, Game.Random.Float( 0.96f, 1.04f ) );
			velocity = Vector3.Reflect( velocity, normal );
			if ( !blocked ) return;
		}
		else
		{
			bool body = hitActor && !Networking.IsActive;
			PlayImpact( hit.HitPosition, normal, !body, !hitActor || body, body ? bodySound : wallSound, Game.Random.Float( 0.96f, 1.04f ) );
			if ( !blocked ) BaseCombatWeapon.ShootBullet( hit, damage, momentum, shooter, GameObject, ["melee", "blunt", "crush", "sledge", "flying_sledge"], hitboxTags: false );
			if ( hitActor ) AddBlood( hit );
		}
		if ( hitActor || glancing )
		{
			// A deflection still finishes the pawn impact after ricocheting.
			velocity *= -0.5f;
			velocity.z += Game.Random.Float( 0, 100 ) * Units.InchesPerUnit;
		}
		// The stock pickup takes half the remaining velocity, with a sideways scatter and upward toss.
		var launch = velocity * 0.5f;
		launch += new Vector3( launch.y, -launch.x, 0 ) * Game.Random.Float( -1, 1 );
		launch.z = System.MathF.Abs( launch.z + Game.Random.Float( 0, 800 ) * Units.InchesPerUnit );
		Drop( launch );
	}
}
