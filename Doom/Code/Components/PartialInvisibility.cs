namespace Doom;

public sealed class PartialInvisibility : TimedPowerup
{

	internal bool DrawFuzz => Remaining > 0 && (Remaining > 128f / 35 || ((int)(Remaining * 35) & 8) != 0);

	internal static Vector3 Scatter( GameObject target, Vector3 direction, float angleStep )
	{
		if ( !target.IsValid() ) return direction;
		var power = target.GetComponent<PartialInvisibility>();
		if ( !(power.IsValid() && power.Remaining > 0) && !target.GetComponent<Spectre>().IsValid() )
			return direction;

		float yaw = (Game.Random.Int( 0, 255 ) - Game.Random.Int( 0, 255 )) * angleStep;
		return Rotation.FromYaw( yaw ) * direction;
	}
}
