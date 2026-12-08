using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class MachinePistol : SelectFire
{
	[Property] public float RefireWait { get; set; }
	[Property] public float[] BurstShots { get; set; }

	struct FiringState
	{
		public TimeSince BurstStart;
		public int Remaining;
		public TimeUntil Recoil;
		public float AccuracyPenalty;
	}

	FiringState right, left;

	protected override float TraceAccuracy
	{
		get
		{
			ref var hand = ref (FiringLeft ? ref left : ref right);
			return Mode == FireMode.Semi && hand.Recoil > 0
				? System.Math.Min( ModeAccuracy.x + hand.AccuracyPenalty, ModeAccuracy.z ) : base.TraceAccuracy;
		}
	}
	public override bool CanReload() => right.Recoil <= 0 && left.Recoil <= 0 && base.CanReload();

	protected override FireMode NextMode => !Networking.IsActive && Mode == FireMode.Semi ? FireMode.Burst
		: Mode == FireMode.Burst ? FireMode.Auto : base.NextMode;

	internal override void ApplyMode()
	{
		base.ApplyMode();
		WeaponModel?.Renderer?.Animation.Parameters.TrySet( "burst", Mode == FireMode.Burst );
		if ( LeftView.IsValid() ) LeftView.Renderer.Animation.Parameters.TrySet( "burst", Mode == FireMode.Burst );
	}

	public override void PrimaryAttack() => Fire( ref right, false );

	public override void SecondaryAttack()
	{
		if ( Powered ) Fire( ref left, true );
		else base.SecondaryAttack();
	}

	void Fire( ref FiringState hand, bool offhand )
	{
		if ( Mode != FireMode.Burst )
		{
			if ( offhand ) base.SecondaryAttack();
			else base.PrimaryAttack();
			if ( Mode == FireMode.Semi && Holder is PlayerController )
			{
				// Rapid clicks interrupt recoil. The accuracy penalty applies to the following shot.
				hand.AccuracyPenalty = hand.Recoil > 0 ? hand.AccuracyPenalty + 0.05f : 0;
				hand.Recoil = FireTweenDuration + ShotTimes.x;
				if ( !Powered ) SetNextSecondaryFire( hand.Recoil );
				if ( offhand ) SetNextSecondaryFire( RefireWait );
				else SetNextPrimaryFire( RefireWait );
			}
			return;
		}

		hand.BurstStart = 0;
		hand.Remaining = BurstShots?.Length ?? 0;
		if ( offhand )
		{
			SetNextSecondaryFire( PrimaryDelay );
			PlayLeftShot( 0 );
			return;
		}
		WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "b_attack" );
		if ( CatAttached ) FireCatShot();
		else PlayAttackSound();
	}

	protected override void Think()
	{
		base.Think();
		ContinueBurst( ref right, false );
		if ( left.Remaining > 0 ) ContinueBurst( ref left, true );
	}

	void ContinueBurst( ref FiringState hand, bool offhand )
	{
		while ( hand.Remaining > 0 && hand.BurstStart >= BurstShots[BurstShots.Length - hand.Remaining] )
		{
			if ( TakePrimaryAmmo() )
			{
				if ( offhand ) FireLeftVolley();
				else FireVolley( Ballistics.Pellets, CatAttached );
			}
			hand.Remaining--;
		}
	}

	protected override void OnHolstered()
	{
		right = left = default;
		base.OnHolstered();
	}
}
