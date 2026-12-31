using Sandbox;

namespace ShadowsOfTheEmpire;

internal static partial class NpcFx
{
	// 48C540 and 48C710. Mutable, bounded by the dying actor. Each pulse
	// takes the actor's current point and its stream's original velocity.
	internal sealed class Sequence
	{
		readonly (int start, Vector3 speed)[] streams = new (int, Vector3)[4];
		int tick;
		readonly bool hoth;
		internal Sequence( bool hoth, int required = 4 )
		{
			this.hoth = hoth;
			for ( int i = 0; i < streams.Length; ++i )
			{
				var direction = Rotation.From( new Angles( -Game.Random.Float( 10, 85 ), Game.Random.Float( -180, 180 ), 0 ) ).Forward;
				var speed = new Vector3( direction.x * Game.Random.Float( 1, 1.5f ), direction.y * Game.Random.Float( 1, 1.5f ),
					direction.z * Game.Random.Float( .5f, 2 ) ) * (hoth ? 50 : 30);
				int delay = i >= required && Game.Random.Float() <= .5f ? -1 : (int)(Game.Random.Float() * 10);
				streams[i] = (delay, speed);
			}
		}

		internal bool Advance( Component actor, Vector3 point )
		{
			foreach ( var stream in streams )
			{
				if ( stream.start < 0 ) continue;
				int frame = (tick - stream.start) switch
				{
					0 => 0, 1 => 1, 2 => 2, 3 => 3, 5 => 4, 7 => 5, 9 => 6, 12 => 7, 15 => 8, _ => -1
				};
				if ( frame < 0 ) continue;
				// 48B86B skips tint writes for the on-foot 0x221 flags.
				var spec = Trail( frame );
				Emit( actor, point, spec.size, frame < 2 ? 1.8f : 2, hoth ? System.Math.Min( frame, 2 ) : 1,
					hoth, hoth ? spec.tint : Gray( 255, 255 ), stream.speed, hoth ? .95f : 1 );
			}
			return ++tick < 26;
		}
	}

	// 739558 + 56 * type. Hoth 9..17, on foot 26..34.
	internal static (float size, Vector4 tint) Trail( int index ) => index switch
	{
		0 => (1, Gray( 255, 255 )),
		1 => (1.25f, Gray( 255, 245 )),
		2 => (1.5f, new Vector4( 5, 30, 30, 240 ) / 255f ),
		3 => (1.75f, new Vector4( 10, 30, 30, 220 ) / 255f ),
		4 => (2.5f, new Vector4( 20, 30, 30, 220 ) / 255f ),
		5 => (3, new Vector4( 20, 30, 30, 210 ) / 255f ),
		6 => (3.8f, Gray( 30, 200 )),
		7 => (4.8f, Gray( 30, 190 )),
		_ => (6, Gray( 30, 180 ))
	};

	internal static void Destruction( Component actor, Vector3 center, bool ship )
	{
		float xy = ship ? 5 : 2.5f;
		float z = ship ? 17.5f : 2.5f;
		float size = ship ? 10 : 6;
		if ( Game.Random.Int( 0, 3 ) == 0 )
		{
			var point = center + Scatter( xy, z );
			Emit( actor, point, size + 8 * Game.Random.Float(), 0 );
			SoundAt( actor, 29, center, Game.Random.Float( .5f, .75f ), 32000 );
		}
		if ( Game.Random.Float() < .5f )
			Emit( actor, center + Scatter( xy, z ), size + 6 * Game.Random.Float(), .5f, 1, tint: Gray( 10, ship ? 30 : 100 ), rejectBusy: true );
	}
}
