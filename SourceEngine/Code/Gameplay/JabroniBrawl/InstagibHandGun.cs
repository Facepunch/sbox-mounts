namespace Source1.JabroniBrawl;

public sealed class InstagibHandGun : InstagibWeapon
{
	public InstagibHandGun() => TracerFrequency = 0;

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		if ( Application.IsDedicatedServer || shot.NoEvents ) return;

		var start = shot.Origin ?? AimRay.Position;
		if ( WeaponModel is SourceViewModel view && view.Renderer.GetAttachmentObject( "fingertip" ) is { IsValid: true } fingertip )
		{
			var anchor = view.EffectAnchor( fingertip );
			start = anchor.WorldPosition;
			MountedEffects.Attach( "handgun_hand", anchor, Mount.GameId );
		}
		// handgun_tracer is built from the same arc, glow and spark children as the Shock Rifle.
		ShockBeam.Create( start, shot.HitPosition );

		var line = Game.Random.Int( 2, 8 );
		if ( Sounds.Sound( $"JB.Weapon.HandGun_InstaGib.Single{line}", Mount.GameId ) is { } sound )
			Sounds.PlayWeaponSound( this, sound );
	}
}
