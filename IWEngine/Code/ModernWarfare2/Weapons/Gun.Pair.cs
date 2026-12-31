namespace IWEngine.ModernWarfare2;

// A second one of the same gun in the left hand
public sealed partial class Gun
{
	/// <summary>The one in the left hand is what shoots right now, for its owner and for everyone.</summary>
	bool _side, _shownSide;
	internal override bool ShootsLeft => _shownSide;

	/// <summary>The left one has a magazine of its own, but both take from the same rounds.</summary>
	void UsePair( GunKind kind )
	{
		SecondaryClipSize = kind.IsPair ? kind.Weapon.ClipSize : 0;
		SecondaryAmmoType = kind.IsPair ? PrimaryAmmoType : null;
		(SecondaryDelay, SecondaryAutomatic) = (PrimaryDelay, PrimaryAutomatic);
		if ( Networking.IsHost && !kind.IsPair ) Clip2 = -1;
		else if ( Networking.IsHost && Clip2 < 0 ) Clip2 = kind.Weapon.ClipSize;
	}

	// Each button is for the hand on its side
	protected override bool WantsPrimaryAttack() => Kind?.IsPair == true ? PrimaryAutomatic ? Input.Down( "attack2" ) : Input.Pressed( "attack2" ) : base.WantsPrimaryAttack();
	protected override bool WantsSecondaryAttack() => Kind?.IsPair == true && (SecondaryAutomatic ? Input.Down( "attack1" ) : Input.Pressed( "attack1" ));
	public override bool CanSecondaryAttack() => Kind?.IsPair == true && !Match.IsFrozen && !IsKnifing && _shotsLeft == 0 && base.CanSecondaryAttack();

	public override void SecondaryAttack()
	{
		if ( Kind is not { } kind ) return;
		_shotsLeft = Math.Max( 1, kind.Burst );
		_side = true;
		Shoot( kind );
	}

	/// <summary>Tell everyone which of both shoots, before they see the shot.</summary>
	void Point( bool left )
	{
		if ( _shownSide == left ) return;
		_shownSide = left;
		ShowSide( left );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void ShowSide( bool left ) => _shownSide = left;

	bool CanReloadLeft => Kind is { IsPair: true } kind && !IsReloading && Clip2 < kind.Weapon.ClipSize && PrimaryAmmoType is { } ammo && GetReserveAmmo( ammo ) > 0;

	/// <summary>Both are filled at once.</summary>
	void FillLeft()
	{
		if ( !Networking.IsHost || Kind is not { IsPair: true } kind || PrimaryAmmoType is not { } ammo ) return;
		int wanted = Math.Min( kind.Weapon.ClipSize - Math.Max( 0, Clip2 ), GetReserveAmmo( ammo ) );
		if ( wanted <= 0 ) return;
		TakeReserveAmmo( ammo, wanted );
		Clip2 = Math.Max( 0, Clip2 ) + wanted;
	}

	protected override void OnReloadFinished()
	{
		base.OnReloadFinished();
		FillLeft();
	}
}
