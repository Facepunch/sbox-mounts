using GoldSrc.Maps;

namespace GoldSrc.CryOfFear;

[Hide]
public sealed class PhotoSpot : MapEntity
{
	[Property] public BBox Bounds { get; set; }

	internal void Photograph( Vector3 point, PlayerController player )
	{
		var localPoint = WorldTransform.PointToLocal( point );
		if ( (Bounds.ClosestPoint( localPoint ) - localPoint).LengthSquared <= 64 * 64 )
			Fire( OnTrigger, player.GameObject );
	}
}
