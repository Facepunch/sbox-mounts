using Sandbox.Npcs;

namespace IWEngine.ModernWarfare2;

// The knife, which everyone has along with whatever is in their hands
public abstract partial class Held
{
	/// <summary>Sandbox uses the game's own key for something else.</summary>
	const string KnifeKey = "H";
	const float KnifeReach = 70, KnifeLunge = 128, CommandoLunge = 176, KnifeWidth = 8, LungeSpeed = 330, KnifeSlack = 80, LungeTime = 0.35f;
	const float CutPush = 4000;

	TimeSince _sinceSwing;
	float _landsAt, _endsAt;
	bool _knifing, _struck, _stabs;

	/// <summary>The owner's hands are busy with the knife.</summary>
	internal bool IsKnifing => _knifing;
	private protected virtual bool CanSwing => true;

	private protected void ReadKnifeKey()
	{
		if ( HandsFull && IsReloading ) CancelReload();
		if ( !HandsFull && Input.Keyboard.Pressed( KnifeKey ) ) Swing();
	}

	/// <summary>Use the knife. Someone who is close gets stabbed, others may get cut.</summary>
	internal void Swing()
	{
		if ( !IsLocal || IsKnifing || !CanSwing || Match.IsFrozen || Kind is not { } kind || View is not { } view ) return;
		var eye = Owner.EyeTransform;
		var near = BulletTrace( new Ray( eye.Position, eye.Forward ), Match.Has( Owner, Perks.Commando ) ? CommandoLunge : KnifeLunge, KnifeWidth ).Run();
		bool stabs = near.Hit && near.GameObject.IsValid() && (near.GameObject.GetComponentInParent<BaseNpc>().IsValid() || near.GameObject.GetComponentInParent<PlayerController>().IsValid()) && kind.Clips.ContainsKey( GunAction.Stab );
		if ( !view.Act( stabs ? GunAction.Stab : GunAction.Slash ) ) return;

		if ( IsReloading ) CancelReload();
		var gun = kind.Weapon;
		(_knifing, _struck, _stabs) = (true, false, stabs);
		(_landsAt, _endsAt) = stabs ? (gun.ChargeDelay, gun.ChargeTime) : (gun.MeleeDelay, gun.MeleeTime);
		SetNextPrimaryFire( _endsAt );
		_sinceSwing = 0;
		if ( stabs && near.Distance > KnifeReach / 2 && Owner.IsOnGround ) Owner.Body.Velocity = eye.Forward.WithZ( 0 ).Normal * MathF.Max( LungeSpeed, near.Distance * 2.6f );
		Sounds?.PlayFlat( Sounds.FirstOf( gun.SwipeSound, "melee_swing_small" ) );
		ShowSwing();
	}

	void TendKnife()
	{
		if ( !IsKnifing ) return;
		if ( !_struck && _sinceSwing >= _landsAt )
		{
			var eye = Owner.EyeTransform;
			var hit = BulletTrace( new Ray( eye.Position, eye.Forward ), KnifeReach, KnifeWidth ).Run();
			// Someone who is still on the way to their target gets a little longer
			_struck = !_stabs || hit.Hit || _sinceSwing > _landsAt + LungeTime;
			if ( hit.Hit && hit.GameObject.IsValid() ) Cut( hit.GameObject, hit.HitPosition, hit.Normal );
		}
		if ( _sinceSwing >= _endsAt ) _knifing = false;
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Cut( GameObject target, Vector3 at, Vector3 normal )
	{
		if ( !target.IsValid() || !Owner.IsValid() || at.Distance( Owner.EyeTransform.Position ) > KnifeReach + KnifeSlack || Kind is not { } kind ) return;
		ShowCut( target, at, normal, GunHit.IsFlesh( target, null ) );
		var from = Owner.EyeTransform.Position;
		var damage = new DamageInfo { Damage = kind.Weapon.MeleeDamage, Attacker = Owner.GameObject, Weapon = GameObject, Position = at, Origin = from, Impulse = (at - from).Normal * CutPush };
		damage.Tags.Add( "slash" );
		damage.Tags.Add( GunHit.MeleeTag );
		target.GetComponentInParent<IDamageable>()?.OnDamage( damage );
	}

	private protected bool _swung;

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void ShowSwing()
	{
		_swung = true;
		if ( Owner.IsValid() )
		{
			Replay.Strikes( Owner.GameObject );
			Owner.GetComponent<SoldierBody>()?.Strike();
		}
		if ( !IsLocal && Owner.IsValid() ) Sounds?.Play( "melee_swing_small", Owner.GameObject, Vector3.Up * 50 );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowCut( GameObject target, Vector3 at, Vector3 normal, bool flesh )
	{
		if ( Sounds is not { } sounds ) return;
		sounds.PlayAt( flesh ? sounds.FirstOf( "melee_knife_stab", "melee_hit" ) : "melee_hit", at );
		if ( flesh ) GunHit.Bleed( sounds, target, at, -normal, true, false, false );
	}
}
