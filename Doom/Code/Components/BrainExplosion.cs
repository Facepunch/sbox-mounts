namespace Doom;

public sealed class BrainExplosion : Component
{
	internal static readonly ThingType Type = new( -16, "brain_explosion", ThingCategory.Effect, "MISL", "BCD", 10, Flags: ThingTypeFlags.Bright );

	private GameObject prefab;
	private float unitScale;
	private TimeUntil untilEnding;
	private float riseSpeed;
	private TimeSince age;

	internal static void Spawn( GameObject prefab, GameObject parent, Vector3 local, float scale, TimeUntil ending )
	{
		var blast = prefab.Clone( new Transform( local ), parent );
		blast.NetworkMode = NetworkMode.Never;
		var effect = blast.GetComponent<BrainExplosion>();
		effect.prefab = prefab;
		effect.unitScale = scale;
		effect.untilEnding = ending;
		effect.riseSpeed = Game.Random.Int( 0, 255 ) * (35f / 128) * scale;
		effect.age = Game.Random.Int( 0, 7 ) / 35f;
		blast.GetComponent<SpriteRenderer>().PlaybackSpeed = 0;
	}

	protected override void OnUpdate()
	{
		if ( !prefab.IsValid() || untilEnding <= 0 || age >= 30f / 35 )
		{
			GameObject.Destroy();
			return;
		}
		var sprite = GetComponent<SpriteRenderer>();
		int frame = (int)(age * 35) / 10;
		if ( frame != sprite.CurrentFrameIndex )
		{
			sprite.CurrentFrameIndex = frame;
			if ( frame == 2 )
			{
				var position = LocalPosition;
				position.x += (Game.Random.Int( 0, 255 ) - Game.Random.Int( 0, 255 )) * unitScale / 32;
				position.z = Game.Random.Int( 0, 255 ) * 2 * unitScale;
				Spawn( prefab, GameObject.Parent, position, unitScale, untilEnding );
			}
		}
		LocalPosition += Vector3.Up * (riseSpeed * Time.Delta);
	}
}
