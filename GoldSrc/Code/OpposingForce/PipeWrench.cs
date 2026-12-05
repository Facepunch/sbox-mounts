using System;
using GoldSrc.HalfLife;

namespace GoldSrc.OpposingForce;

[Title( "Pipe Wrench" ), Category( "Opposing Force" )]
[WeaponPickup( "pipe_wrench", null, 0, WeaponBucket.Melee, 1, ClassName = "pipewrench", Mount = "opfor", SelectionBucket = 0, Weight = 2 )]
public sealed class PipeWrench : OpposingForceMelee
{
	private enum ChargeState { Ready, WindingUp, Releasing }
	private ChargeState _charge;
	private TimeSince _timeCharged;
	private TimeUntil _release, _bigSwing, _fullDamageAt;
	private int _hit;

	protected override float StrikeDamage => 20;

	internal override void Configure()
	{
		base.Configure();
		PrimaryDelay = 0.7f;
		SecondaryDelay = 0.1f;
		SecondaryAutomatic = true;
	}

	internal override (string Name, float? Delay) IdleAnimation
	{
		get
		{
			if ( _charge == ChargeState.WindingUp ) return ("attackbigloop", 0.1f);
			var pick = Game.Random.Float();
			return pick <= 0.5f ? ("idle3", 3) : pick <= 0.9f ? ("idle1", 2) : ("idle2", 3);
		}
	}

	public override bool CanPrimaryAttack() => _charge == ChargeState.Ready && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => _charge != ChargeState.Releasing && base.CanSecondaryAttack();

	public override void PrimaryAttack()
	{
		if ( _charge == ChargeState.Ready ) base.PrimaryAttack();
	}

	protected override void PrimaryStrike( SceneTraceResult hit )
	{
		if ( !hit.Hit )
		{
			ResolveStrike( hit, 0, $"attack{Game.Random.Int( 1, 3 )}miss", $"pwrench_miss{Game.Random.Int( 1, 2 )}", 0 );
			SetNextFire( 0.7f );
			_fullDamageAt = 1 + PrimaryDelay;
			return;
		}

		var flesh = StruckFlesh( hit );
		var playerDuel = Holder is PlayerController && hit.GameObject?.GetComponentInParent<PlayerController>() is not null;
		var damage = playerDuel || _fullDamageAt <= 0 ? StrikeDamage : StrikeDamage * 0.5f;
		var sound = flesh ? $"pwrench_hitbod{Game.Random.Int( 1, 3 )}" : $"pwrench_hit{Game.Random.Int( 1, 2 )}";
		ResolveStrike( hit, damage, (_hit++ & 1) == 0 ? "attack2hit" : "attack3hit", sound, 0.275f );
		SetNextFire( 0.5f );
		_fullDamageAt = 1.5f;
	}

	public override void SecondaryAttack()
	{
		if ( _charge == ChargeState.Releasing ) return;
		if ( _charge == ChargeState.Ready )
		{
			CancelRetry();
			_charge = ChargeState.WindingUp;
			_timeCharged = 0;
			ViewModel?.GetComponent<StudioWeaponView>()?.Play( "attackbigwind" );
		}
		_release = 0.2f;
		SetNextSecondaryFire( 0.1f );
	}

	protected override void Think()
	{
		base.Think();
		if ( _charge == ChargeState.WindingUp && _release <= 0 && _timeCharged >= 1 )
		{
			_charge = ChargeState.Releasing;
			_bigSwing = 0.1f;
			SetNextFire( 1.2f );
		}
		if ( _charge != ChargeState.Releasing || _bigSwing > 0 ) return;
		_charge = ChargeState.Ready;
		var hit = TraceSwing( AimRay );
		var sample = !hit.Hit ? "pwrench_big_miss" : StruckFlesh( hit )
			? $"pwrench_big_hitbod{Game.Random.Int( 1, 2 )}" : $"pwrench_big_hit{Game.Random.Int( 1, 2 )}";
		var damage = MathF.Min( 150, 25 + StrikeDamage * _timeCharged );
		ResolveStrike( hit, damage, hit.Hit ? "attackbighit" : "attackbigmiss", sample, 0, recoil: hit.Hit ? 2 : 0 );
	}

	protected override void OnHolstered()
	{
		_charge = ChargeState.Ready;
		base.OnHolstered();
	}
}
