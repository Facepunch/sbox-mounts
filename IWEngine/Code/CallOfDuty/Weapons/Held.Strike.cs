namespace IWEngine.CallOfDuty;

// Hitting someone with the gun itself
public abstract partial class Held
{
	/// <summary>Sandbox uses the game's own key to run.</summary>
	const string StrikeKey = "H";
	const float StrikeReach = 64, StrikeWidth = 8, StrikeSlack = 80, StrikePush = 4000;

	bool _strikes, _struck;
	TimeSince _sinceStrike;

	/// <summary>The owner is in the middle of it.</summary>
	internal bool IsStriking => _strikes;
	private protected virtual bool CanStrike => !_strikes && Kind is { Weapon.MeleeDamage: > 0 };

	private protected void ReadStrikeKey()
	{
		if ( HandsFull && IsReloading ) CancelReload();
		if ( !HandsFull && Input.Keyboard.Pressed( StrikeKey ) ) Strike();
	}

	/// <summary>Hit whoever is close.</summary>
	internal void Strike()
	{
		if ( !IsLocal || IsAway || !CanStrike || Kind is not { } kind ) return;
		if ( IsReloading ) CancelReload();
		SetNextPrimaryFire( kind.Weapon.MeleeTime );
		_strikes = true;
		_struck = false;
		_sinceStrike = 0;
		View?.Act( GunAction.Melee );
		Sounds?.PlayFlat( SwingSound );
		ShowSwing();
	}

	string SwingSound => Kind is { Weapon.IsPistol: false, IsGrenade: false } ? "melee_swing_large" : "melee_swing_small";

	void TendStrike()
	{
		if ( !_strikes || Kind is not { } kind ) return;
		if ( !_struck && _sinceStrike >= kind.Weapon.MeleeDelay )
		{
			_struck = true;
			var eye = Owner.EyeTransform;
			var hit = BulletTrace( new Ray( eye.Position, eye.Forward ), StrikeReach, StrikeWidth ).Run();
			if ( hit.Hit && hit.GameObject.IsValid() ) Hit( hit.GameObject, hit.HitPosition, hit.Normal );
		}
		if ( _sinceStrike >= kind.Weapon.MeleeTime ) _strikes = false;
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Hit( GameObject target, Vector3 at, Vector3 normal )
	{
		if ( !target.IsValid() || !Owner.IsValid() || at.Distance( Owner.EyeTransform.Position ) > StrikeReach + StrikeSlack || Kind is not { } kind ) return;
		ShowHit( target, at, normal, GunHit.IsFlesh( target, null ) );
		var from = Owner.EyeTransform.Position;
		var damage = new DamageInfo { Damage = kind.Weapon.MeleeDamage, Attacker = Owner.GameObject, Weapon = GameObject, Position = at, Origin = from, Impulse = (at - from).Normal * StrikePush };
		damage.Tags.Add( GunHit.MeleeTag );
		target.GetComponentInParent<IDamageable>()?.OnDamage( damage );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void ShowSwing()
	{
		if ( !Owner.IsValid() ) return;
		Replay.Strikes( Owner.GameObject );
		Owner.GetComponent<SoldierBody>()?.Strike();
		if ( IsLocal ) Replay.Hears( Mount, SwingSound, Owner.WorldPosition + Vector3.Up * 50 );
		else Sounds?.Play( SwingSound, Owner.GameObject, Vector3.Up * 50 );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowHit( GameObject target, Vector3 at, Vector3 normal, bool flesh )
	{
		Sounds?.PlayAt( "melee_hit", at );
		if ( flesh ) GunHit.Bleed( target, at, -normal, true );
	}
}
