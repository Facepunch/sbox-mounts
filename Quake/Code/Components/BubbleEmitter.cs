namespace Quake;

[Hide]
public sealed class BubbleEmitter : Component
{
	[Property] public Sprite Sprite { get; set; }
	private TimeUntil next;

	protected override void OnStart()
	{
		if ( Application.IsHeadless ) { Enabled = false; return; }
		next = 1;
	}

	protected override void OnUpdate()
	{
		if ( next > 0 ) return;
		next = Game.Random.Float( 0.5f, 1.5f );
		Spawn( WorldPosition, Vector3.Up * 15, false );
	}

	internal void Spawn( Vector3 position, Vector3 velocity, bool split )
	{
		if ( Sprite?.Animations.FirstOrDefault()?.Frames.FirstOrDefault()?.Texture is not { } texture ) return;
		var bubble = new GameObject( GameObject, true, "Bubble" ) { WorldPosition = position, NetworkMode = NetworkMode.Never };
		var renderer = bubble.AddComponent<SpriteRenderer>();
		renderer.Sprite = Sprite;
		renderer.Size = new Vector2( System.Math.Max( texture.Width, texture.Height ) );
		renderer.Shadows = false;
		renderer.PlaybackSpeed = 0;
		renderer.CurrentFrameIndex = split ? 1 : 0;
		bubble.AddComponent<Bubble>().StartRising( this, velocity, split );
	}
}

[Hide]
public sealed class Bubble : Component
{
	private BubbleEmitter source;
	private Vector3 velocity;
	private TimeUntil nextBob;
	private int tick;

	internal void StartRising( BubbleEmitter emitter, Vector3 initial, bool split )
	{
		source = emitter;
		velocity = initial;
		tick = split ? 10 : 0;
		nextBob = 0.5f;
	}

	protected override void OnUpdate()
	{
		WorldPosition += velocity * Time.Delta;
		if ( nextBob > 0 ) return;
		nextBob = 0.5f;
		if ( ++tick == 20 ) { GameObject.Destroy(); return; }
		if ( tick == 4 )
		{
			tick = 10;
			GetComponent<SpriteRenderer>().CurrentFrameIndex = 1;
			if ( source.IsValid() ) source.Spawn( WorldPosition, velocity, true );
			if ( GetComponentInParent<LiquidMap>() is { } map && map.Sample( WorldPosition + Vector3.Up * 8 ) == LiquidMap.Liquid.Dry )
			{
				GameObject.Destroy();
				return;
			}
		}
		float Drift( float v ) => v switch { > 10 => 5, < -10 => -5, _ => v };
		float z = velocity.z + Game.Random.Float( 10, 20 );
		velocity = new Vector3( Drift( velocity.x + Game.Random.Float( -10, 10 ) ), Drift( velocity.y + Game.Random.Float( -10, 10 ) ), z > 30 ? 25 : z );
	}
}
