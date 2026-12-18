using System.Globalization;

namespace Source1.Csgo;

public sealed class Revolver : Firearm
{
	TimeUntil? _ready;
	bool _alternate;

	protected override void OnControl()
	{
		if ( Input.Down( "attack1" ) && CanPrimaryAttack() && !IsDeploying && !Input.Down( "reload" ) )
		{
			if ( !_ready.HasValue && Setup.ViewModel is { } model )
			{
				var sequences = ModelSequences.Of( model );
				var clip = sequences.FindActivity( "ACT_VM_HAULBACK" );
				var fire = sequences.Get( clip )?.Events.FirstOrDefault( e => e.Name == "AE_WPN_PRIMARYATTACK" );
				if ( fire is not null && float.TryParse( fire.Options, CultureInfo.InvariantCulture, out var delay ) )
				{
					_ready = WeaponClips.Duration( model, clip ) * fire.Cycle + delay;
					(WeaponModel as SourceViewModel)?.OnSecondaryWindup();
				}
			}
		}
		else if ( _ready.HasValue )
		{
			_ready = null;
			if ( WeaponModel is SourceViewModel view ) view.OnThrow( view.Idle );
		}
		base.OnControl();
	}

	protected override bool WantsPrimaryAttack() => _ready.HasValue ? _ready.Value <= 0 : base.WantsPrimaryAttack();

	public override void PrimaryAttack()
	{
		_ready = null;
		base.PrimaryAttack();
	}

	public override bool HasSecondaryAmmo() => HasPrimaryAmmo();
	public override bool CanSecondaryAttack() => !_ready.HasValue && NextSecondaryFire <= 0 && CanPrimaryAttack() && !IsDeploying;
	public override void SecondaryAttack()
	{
		_alternate = true;
		base.PrimaryAttack();
		_alternate = false;
		SetNextFire( SecondaryDelay );
	}

	protected override bool AlternateMode => _alternate;
	internal override string SelectAttackClip( WeaponClips clips ) => _alternate ? clips.SecondaryFire : base.SelectAttackClip( clips );

	protected override void OnHolstered()
	{
		_ready = null;
		base.OnHolstered();
	}
}
