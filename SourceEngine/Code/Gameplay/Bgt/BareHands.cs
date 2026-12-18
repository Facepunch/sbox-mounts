namespace Source1.Bgt;

public sealed class BareHands : Weapon
{
	public override void DrawCrosshair( Painter painter, Vector2 center ) => Mount.DrawCrosshair( this, painter, center );

	public override void PrimaryAttack() => Gesture( false );
	public override void SecondaryAttack() => Gesture( true );

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void Gesture( bool secondary )
	{
		if ( WeaponModel is SourceViewModel view )
			view.PlaySequence( secondary ? view.SecondaryFire : view.Fire );
		PostWeaponEvent( WeaponEvents.Attack );
	}
}
