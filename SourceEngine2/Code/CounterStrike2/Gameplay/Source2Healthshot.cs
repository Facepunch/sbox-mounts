using System.Collections.Generic;
using System.Linq;
using Sandbox;
using System;

namespace SourceEngine2.CounterStrike2;

public sealed class Source2Healthshot : BaseCombatWeapon
{
	public Source2Healthshot() => UsesAmmo = false;

	public override void PrimaryAttack()
	{
		SetNextPrimaryFire( 2 );
		WeaponModel?.OnAttack( null, null );
		Heal();
	}

	[Rpc.Host]
	private void Heal()
	{
		if ( GetComponentInParent<Component.IDamageable>() is { Health: > 0 and < 100 } holder )
			holder.Health = Math.Min( holder.Health + 50, 100 );
	}
}
