using System;

namespace Doom;

[Title( "Line Teleport Exit" )]
public sealed class LineTeleportExit : Component
{
	// The endpoints carry the resting floor heights on the front and back sides.
	[Property] public Vector3 Start { get; set; }
	[Property] public Vector3 End { get; set; }
	[Property] public MovableSector Front { get; set; }
	[Property] public MovableSector Back { get; set; }
	[Property] public bool Reversed { get; set; }

	internal bool Resolve( SpecialLine entry, Vector3 position, bool player, out Vector3 point, out Rotation turn )
	{
		var from = entry.End - entry.Start;
		var to = (End - Start).WithZ( 0 );
		point = default;
		turn = Rotation.Identity;
		if ( from.LengthSquared == 0 || to.LengthSquared == 0 ) return false;

		var offset = position - entry.Start;
		float along = MathF.Abs( from.x ) > MathF.Abs( from.y ) ? offset.x / from.x : offset.y / from.y;
		float front = Front.IsValid() ? Front.FloorHeight * Front.Scale : Start.z;
		float back = Back.IsValid() ? Back.FloorHeight * Back.Scale : End.z;
		var normal = new Vector3( to.y, -to.x, 0 ).Normal;
		point = Start + to * (Reversed ? along : 1 - along);
		point = point.WithZ( MathF.Max( front, back ) ) + normal * (Reversed || (player && front < back) ? -0.01f : 0.01f);
		turn = Rotation.FromYaw( to.EulerAngles.yaw - from.EulerAngles.yaw + (Reversed ? 0 : 180) );
		return true;
	}
}
