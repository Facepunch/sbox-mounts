using Sandbox.Npcs;

namespace BlackOps2;

// The knife, which everyone who has a gun also has
public sealed partial class Gun
{
	const float KnifeReach = 70, KnifeLunge = 110, KnifeWidth = 8, KnifeDelay = 0.12f, LungeSpeed = 330, KnifeSlack = 80;

	KnifeView _knife;
	TimeSince _sinceSwing;
	bool _struck;

	/// <summary>The owner's hands are busy with a knife.</summary>
	internal bool IsKnifing => _knife.IsValid();
	/// <summary>With a knife, a bottle or anything else that isn't this gun.</summary>
	internal bool IsBusy => IsKnifing || ZombiesMode.IsBusy( Owner );

	/// <summary>Bring the gun back up after something else was in the hands.</summary>
	internal void TakeUp()
	{
		if ( IsLocal ) View?.Return();
	}

	/// <summary>Stop whatever it does, as something else comes into the hands.</summary>
	internal void MakeWay()
	{
		StopReload();
		IsAiming = false;
		_burst = 0;
	}

	/// <summary>Use a knife. Someone who is close gets stabbed, others may get cut.</summary>
	internal bool Swing( GunKind blade )
	{
		if ( !IsLocal || IsBusy || IsDiving ) return false;
		var eye = Owner.EyeTransform;
		var near = BulletTrace( new Ray( eye.Position, eye.Forward ), KnifeLunge, KnifeWidth ).Run();
		bool stabs = near.Hit && near.GameObject.IsValid() && near.GameObject.GetComponentInParent<BaseNpc>().IsValid();
		_knife = (stabs ? KnifeView.Show( this, blade, GunAction.Stab ) : null) ?? KnifeView.Show( this, blade, GunAction.Slash );
		if ( !IsKnifing ) return false;

		MakeWay();
		_sinceSwing = 0;
		_struck = false;
		if ( stabs && near.Distance > KnifeReach / 2 && Owner.IsOnGround ) Owner.Body.Velocity = eye.Forward.WithZ( 0 ).Normal * LungeSpeed;
		// Better knives say so themselves
		if ( blade.Weapon.Name == "knife_zm" ) Sounds?.PlayFlat( "wpn_melee_whoosh_plr" );
		ShowSwing();
		return true;
	}

	/// <summary>Show off a knife that was just bought.</summary>
	internal void Flourish( GunKind blade )
	{
		if ( !IsLocal ) return;
		PutKnifeAway();
		StopReload();
		_struck = true;
		_knife = KnifeView.Show( this, blade, GunAction.FirstRaise );
	}

	void TendKnife()
	{
		if ( !IsKnifing ) return;
		if ( !_struck && _sinceSwing > KnifeDelay )
		{
			_struck = true;
			var eye = Owner.EyeTransform;
			var hit = BulletTrace( new Ray( eye.Position, eye.Forward ), KnifeReach, KnifeWidth ).Run();
			if ( hit.Hit && hit.GameObject.IsValid() ) Cut( hit.GameObject, hit.HitPosition, hit.Normal );
		}
		if ( !_knife.IsOver ) return;
		PutKnifeAway();
		View?.Return();
	}

	void PutKnifeAway()
	{
		if ( _knife.IsValid() ) _knife.GameObject.Destroy();
		_knife = null;
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Cut( GameObject target, Vector3 at, Vector3 normal )
	{
		if ( !target.IsValid() || !Owner.IsValid() || at.Distance( Owner.EyeTransform.Position ) > KnifeReach + KnifeSlack || ZombiesMode.Current?.BladeOf( Owner ) is not { } blade ) return;
		bool flesh = GunHit.IsFlesh( target, null );
		ShowCut( target, at, normal, flesh );
		// Survivors don't hurt each other
		if ( target.GetComponentInParent<PlayerController>().IsValid() ) return;
		var damage = new DamageInfo { Damage = blade.Weapon.MeleeDamage, Attacker = Owner.GameObject, Weapon = GameObject, Position = at, Origin = Owner.EyeTransform.Position };
		damage.Tags.Add( "slash" );
		damage.Tags.Add( GunHit.KnifeTag );
		target.GetComponentInParent<IDamageable>()?.OnDamage( damage );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void ShowSwing()
	{
		if ( !Owner.IsValid() ) return;
		Owner.GetComponent<SoldierBody>()?.Slash();
		if ( !IsLocal ) Sounds?.Play( "wpn_melee_whoosh_npc", Owner.GameObject, Vector3.Up * 50 );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowCut( GameObject target, Vector3 at, Vector3 normal, bool flesh )
	{
		if ( Sounds is not { } sounds ) return;
		sounds.PlayAt( flesh ? "wpn_melee_knife_hit_body" : "wpn_melee_knife_hit_other", at );
		if ( flesh ) GunHit.Bleed( sounds, target, at, -normal, false, true, true );
	}
}
