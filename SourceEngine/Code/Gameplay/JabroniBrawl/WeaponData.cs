namespace Source1.JabroniBrawl;

internal sealed class WeaponData : SourceModelWeaponData
{
	// Default of jb_wep_base_viewpunchmult in the shipped game.
	const float ViewPunchScale = 1.055f;

	internal ViewKick? Kick { get; }
	internal ViewKick? AlternateKick { get; }

	internal WeaponData( VmtNode recoil )
	{
		if ( recoil is null ) return;

		Kick = ReadKick( recoil );
		AlternateKick = recoil.GetBlock( "AlternateForce" ) is { } alternate ? ReadKick( alternate ) : Kick;
	}

	internal ViewKick? RecoilForMode( bool alternate ) => alternate ? AlternateKick : Kick;

	static ViewKick ReadKick( VmtNode block )
	{
		var values = new VmtParameters( block.Values, block.Name );
		// Jabroni stores positive values for up and right.
		return new(
			new( -values.Float( "MaxY" ), -values.Float( "MinY" ) ),
			new( -values.Float( "MaxX" ), -values.Float( "MinX" ) ),
			values.Boolean( "SmoothKick" ) );
	}

	internal readonly record struct ViewKick( Vector2 Pitch, Vector2 Yaw, bool Smooth )
	{
		internal void Apply( Weapon weapon )
		{
			weapon.PunchPitch = Pitch * ViewPunchScale;
			weapon.PunchYaw = Yaw * ViewPunchScale;
			weapon.PunchRoll = Vector2.Zero;
			weapon.PunchResponse = Smooth ? Weapon.PunchResponses.AddImpulse : Weapon.PunchResponses.AddAngle;
		}
	}
}
