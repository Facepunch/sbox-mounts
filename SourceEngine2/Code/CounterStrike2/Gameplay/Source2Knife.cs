using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
namespace SourceEngine2.CounterStrike2;

public sealed class Source2Knife : BaseCombatWeapon
{
	internal bool Heavy { get; private set; }
	internal bool Landed { get; private set; }

	public Source2Knife() => UsesAmmo = false;

	public override bool CanSecondaryAttack() => NextSecondaryFire <= 0;

	public override void PrimaryAttack() => Swing( false );

	public override void SecondaryAttack() => Swing( true );

	private void Swing( bool heavy )
	{
		var aim = AimRay;
		var range = heavy ? 48 : 64;
		var trace = Scene.Trace.Ray( aim, range ).IgnoreGameObjectHierarchy( GameObject.Root ).Size( 8 ).Run();
		Heavy = heavy;
		Landed = trace.Hit;
		var delay = heavy ? 1f : trace.Hit ? 0.5f : 0.4f;
		SetNextPrimaryFire( delay );
		SetNextSecondaryFire( delay );

		ShootEffects( new ShotEffect( trace.Hit ? trace.HitPosition : aim.Project( range ), trace.Hit, trace.Normal, trace.GameObject, trace.Surface, aim.Position ) );

		if ( !trace.Hit )
			return;

		var behind = trace.GameObject.IsValid() && trace.GameObject.WorldRotation.Forward.Dot( aim.Forward ) > 0.5f;
		var damage = heavy ? behind ? 180 : 65 : behind ? 90 : 40;
		trace.Direction = aim.Forward;
		ShootBullet( trace, damage, damage * 100, hitboxTags: false );
	}
}
