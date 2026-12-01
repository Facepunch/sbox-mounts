namespace Source1.JabroniBrawl;

public sealed class Drilldo : MeleeWeapon
{
	const float Cycle = 0.19f;
	const string ViewPath = "models/weapons/v_drilldo";
	const string WorldPath = "models/weapons/w_drilldo";

	bool _alternateHand;
	TimeUntil _handVisible;

	public Drilldo()
	{
		Range = 48;
		Damage = 20;
		PrimaryDelay = SecondaryDelay = SwingDelay = MissSwingDelay = Cycle;
		PrimaryAutomatic = SecondaryAutomatic = true;
		PunchPitch = new( -0.5f, 0.5f );
		PunchYaw = new( -0.5f, 0.5f );
		PunchResponse = PunchResponses.AddImpulse;
	}

	public override bool CanPrimaryAttack() => !IsDeploying && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => !IsDeploying && NextSecondaryFire <= 0;

	public override void PrimaryAttack() => Swing( false );
	public override void SecondaryAttack() => Swing( true );

	void Swing( bool alternate )
	{
		var aim = AimRay;
		var contact = TraceSwing( aim );
		SetNextFire( contact.Hit ? SwingDelay : MissSwingDelay );
		ShowHand( alternate );
		MeleeSwingEffects( aim.Position, contact.EndPosition, alternate, playSound: !contact.Hit,
			clip: alternate ? "altfire" : "fire", missSound: "single_shot" );
		if ( contact.Hit )
			MeleeHit( contact, Damage, Damage * DamageForce.ImpulsePerDamage, "melee_hit" );
		KickView();
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void ShowHand( bool alternate )
	{
		_alternateHand = alternate;
		_handVisible = Cycle;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Application.IsDedicatedServer ) return;

		var safe = Mount.UseSfwModels ? "_sfw" : "";
		Mount.UpdateWeaponModel( ViewModel, ViewPath + safe + ".mdl" );
		Mount.UpdateWeaponModel( DroppedGameObject, WorldPath + safe + ".mdl" );
		var hand = _handVisible <= 0 ? "" : _alternateHand ? "_r" : "_l";
		Mount.UpdateWeaponModel( WorldModel, WorldPath + hand + safe + ".mdl" );
	}
}
