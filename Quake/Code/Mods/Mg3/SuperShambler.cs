namespace Quake.Mods.Mg3;

public sealed class SuperShambler : Shambler
{
	private TimeUntil nextCast;
	protected override int PulseCount => 3;

	protected override Activity ChooseAttack( Vector3 target )
	{
		var offset = WorldPosition - target;
		if ( offset.Length < 110 )
			return Game.Random.Float() < 0.8f ? Activity.Smash : Game.Random.Float() < 0.5f ? Activity.Left : Activity.Right;
		if ( offset.Length < 200 || nextCast > 0 )
		{
			var side = Vector3.Dot( WorldRotation.Right, offset.Normal );
			return side < 0.45f ? Activity.Right : side < 0.9f ? Activity.Left : Activity.Smash;
		}
		bool longCast = Game.Random.Float() > 0.4f;
		nextCast = longCast ? 5 : 3;
		return longCast ? Activity.LongLightning : Activity.Lightning;
	}
}
