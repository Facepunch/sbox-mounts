namespace Quake.Mods.ArcaneDimensions;

[Hide]
public sealed class PoolBubbles : Component
{
	[Property] public HealingPool Pool { get; set; }
	[Property] public Sprite Sprite { get; set; }
	[Property] public Vector3 Size { get; set; }
	[Property] public float Height { get; set; }
	[Property] public int Limit { get; set; }
	[Property] public float Interval { get; set; }
	private readonly List<PoolBubble> bubbles = [];
	private TimeUntil next;

	protected override void OnUpdate()
	{
		if ( Application.IsHeadless || !Pool.IsValid() || !Pool.Active || next > 0 ) return;
		next = Interval * Game.Random.Float( 1, 2 );
		bubbles.RemoveAll( bubble => !bubble.IsValid() );
		if ( bubbles.Count >= Limit || Sprite?.Animations.FirstOrDefault()?.Frames.FirstOrDefault()?.Texture is not { } texture ) return;
		var bottom = WorldPosition - Vector3.Up * Size.z * 0.5f;
		var offset = new Vector3( Game.Random.Float( -0.5f, 0.5f ) * Size.x, Game.Random.Float( -0.5f, 0.5f ) * Size.y, 0 );
		var go = new GameObject( GameObject, true, "Healing bubble" ) { WorldPosition = bottom + offset, NetworkMode = NetworkMode.Never };
		var sprite = go.AddComponent<SpriteRenderer>();
		sprite.Sprite = Sprite;
		sprite.Size = new Vector2( System.Math.Max( texture.Width, texture.Height ) );
		sprite.Shadows = false;
		sprite.PlaybackSpeed = 0;
		sprite.CurrentFrameIndex = (int)System.MathF.Round( Game.Random.Float( 0, 3 ) );
		var bubble = go.AddComponent<PoolBubble>();
		bubble.Top = bottom.z + Height;
		bubbles.Add( bubble );
	}
}

[Hide]
public sealed class PoolBubble : Component
{
	internal float Top { get; set; }
	private Vector3 velocity = new( Game.Random.Float( -5, 5 ), Game.Random.Float( -5, 5 ), Game.Random.Float( 10, 25 ) );
	private int age = (int)System.MathF.Round( Game.Random.Float( 0, 4 ) );
	private TimeUntil change = Game.Random.Float( 0.5f, 1 );

	protected override void OnUpdate()
	{
		var destination = WorldPosition + velocity * Time.Delta;
		if ( Scene.Trace.Ray( WorldPosition, destination ).WithoutTags( "trigger" ).IgnoreGameObjectHierarchy( GameObject.Parent ).Run().Hit )
		{
			GameObject.Destroy();
			return;
		}
		WorldPosition = destination;
		if ( change > 0 ) return;
		if ( WorldPosition.z > Top || age++ >= 15 )
		{
			GameObject.Destroy();
			return;
		}
		change = Game.Random.Float( 0.5f, 1 );
		var drift = Game.Random.Float() < 0.5f ? Vector3.Forward : Vector3.Left;
		velocity = drift * Game.Random.Float( -4, 4 ) + Vector3.Up * (velocity.z + Game.Random.Float());
	}
}
