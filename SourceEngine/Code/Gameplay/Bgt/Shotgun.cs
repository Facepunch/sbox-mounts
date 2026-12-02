using System;

namespace Source1.Bgt;

public sealed class Shotgun : Firearm
{
	protected override bool KickView( Angles? punchOverride = null )
	{
		if ( HasOwner && !Owner.IsProxy && Owner.Body.IsValid() )
		{
			// Only the horizontal component of the aim pushes the shooter back.
			var forward = Owner.EyeTransform.Forward.WithZ( 0 );
			if ( MathF.Abs( forward.x ) + MathF.Abs( forward.y ) > 0.01f )
				Owner.Body.Velocity -= forward * (Owner.IsOnGround ? 250f : 250f / 3);
		}

		return base.KickView( punchOverride );
	}
}
