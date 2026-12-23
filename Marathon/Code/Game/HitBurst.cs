namespace Marathon.Game;

/// <summary>What an enemy gives off when it is shot.</summary>
public enum HitKind
{
	/// <summary>Sparks off a robot's armour.</summary>
	Metal,
	/// <summary>A shield taking a round.</summary>
	Shield,
	/// <summary>A runner's blood.</summary>
	Blood,
	/// <summary>The gel anomalies are full of.</summary>
	Gel,
}

/// <summary>
/// A hit or a death: flashes, sparks, splatter and squares of light, put together from the game's own effect
/// textures. The game moves these with programs that run on the graphics card, so how they move is the mount's choice
/// (docs/effects.md).
/// </summary>
[Title( "Marathon Hit Burst" ), Category( "Marathon" )]
public sealed class HitBurst : Component
{
	const float Metre = GlowDrawing.Metre;

	/// <summary>The robots' own effect tint, from their emitters.</summary>
	static readonly Color Pale = new( 0.51f, 0.8f, 1 );
	/// <summary>The tick's gel, from its burst's material.</summary>
	static readonly Color Orange = new( 0.806f, 0.101f, 0.044f );
	/// <summary>Not found in the files; chosen by us.</summary>
	static readonly Color Blue = new( 0.03f, 0.16f, 0.62f );

	const uint Star = 0x80AAF239, Rays = 0x80AAF22F, Bloom = 0x80A5DD9A, Ring = 0x80AAF231, Square = 0x80A5CF64, Dots = 0x80A5CF62,
		Letters = 0x80A5CFE4, Splat = 0x80A5CEDB, Speckle = 0x80A5C209, Tuft = 0x80A5CE86;

	/// <summary>Bursts at once; a crowd being shot shows the newest.</summary>
	const int Most = 24;
	static readonly List<HitBurst> alive = [];

	HitKind kind;
	bool death;
	Vector3 normal;
	float age, life;
	(Vector3 Way, float Life, float Size, float Turn)[] bits = [];
	GlowDrawing drawing;

	internal static HitKind Of( EnemyKind enemy ) => enemy is null || enemy.Role == EnemyRole.Runner ? HitKind.Blood : enemy.Group.Contains( "UESC" ) ? HitKind.Metal : HitKind.Gel;

	internal static void Show( Scene scene, Vector3 at, Vector3 normal, HitKind kind, bool death = false )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() ) return;
		if ( scene.Camera is { } camera && camera.WorldPosition.Distance( at ) > 120 * Metre ) return;
		alive.RemoveAll( x => !x.IsValid() );
		if ( alive.Count >= Most ) { alive[0].GameObject.Destroy(); alive.RemoveAt( 0 ); }
		var go = scene.CreateObject();
		go.Name = "hit burst";
		go.NetworkMode = NetworkMode.Never;
		go.WorldPosition = at;
		var burst = go.Components.Create<HitBurst>();
		(burst.kind, burst.death, burst.normal) = (kind, death, normal.IsNearZeroLength ? Vector3.Up : normal.Normal);
		burst.Scatter();
		alive.Add( burst );
	}

	void Scatter()
	{
		var random = System.Random.Shared;
		int count = (kind, death) switch
		{
			(HitKind.Metal, true ) => 22,
			(HitKind.Metal, false ) => 6,
			(HitKind.Shield, true ) => 16,
			(HitKind.Shield, false ) => 3,
			(_, true ) => 9,
			_ => 3,
		};
		float speed = kind is HitKind.Metal ? death ? 7 : 5 : kind is HitKind.Shield ? death ? 3 : 1 : death ? 4.5f : 2.6f;
		life = kind switch { HitKind.Metal => death ? 0.9f : 0.4f, HitKind.Shield => death ? 0.6f : 0.22f, _ => death ? 0.7f : 0.4f };
		bits = Enumerable.Range( 0, count ).Select( _ => (
			(death ? Vector3.Random.Normal + Vector3.Up * 0.4f : normal + Vector3.Random * 0.8f).Normal * speed * Metre * random.Float( 0.35f, 1 ),
			life * random.Float( 0.45f, 1 ), random.Float( 0.6f, 1.3f ), random.Float( 0, 6.28f )) ).ToArray();
	}

	protected override void OnStart() => drawing = new GlowDrawing( Scene.SceneWorld );
	protected override void OnDestroy() { drawing?.Delete(); alive.Remove( this ); }

	protected override void OnUpdate()
	{
		age += Time.Delta;
		if ( age > life ) { GameObject.Destroy(); return; }
		if ( drawing is null || Scene.Camera is not { } camera ) return;
		// A little towards the eye, or the body it is on would hide half of it.
		var eye = camera.WorldPosition;
		var at = WorldPosition + (eye - WorldPosition).Normal * MathF.Min( death ? 14 : 5, WorldPosition.Distance( eye ) * 0.3f );
		drawing.Begin( at, eye );
		switch ( kind )
		{
			case HitKind.Metal: Metal( at ); break;
			case HitKind.Shield: Shield( at ); break;
			default: Wet( at, kind == HitKind.Blood ? Blue : Orange ); break;
		}
		drawing.End();
	}

	/// <summary>1 at the start, 0 once <paramref name="time"/> has gone by.</summary>
	float Left( float time ) => MathF.Max( 0, 1 - age / time );

	void Metal( Vector3 at )
	{
		float size = death ? 1.5f * Metre : 0.42f * Metre, flash = death ? 0.16f : 0.1f;
		if ( Left( flash ) is var f and > 0 )
		{
			drawing.Burst( at, size * (1.2f - 0.4f * f), bits[0].Turn, bits[0].Size > 0.95f ? Star : Rays, Color.White, 2.5f, f, ramp: true );
			if ( death ) drawing.Burst( at, size * 1.6f, bits[1].Turn, Bloom, Color.White, 0.8f, f, ramp: true );
		}
		foreach ( var (way, last, wide, _) in bits )
		{
			if ( age >= last ) continue;
			// Slowed by the air, pulled down.
			float gone = (1 - MathF.Exp( -4 * age )) / 4, fall = 0.5f * 9.81f * Metre * age * age, left = 1 - age / last;
			var now = way * MathF.Exp( -4 * age ) + Vector3.Down * 9.81f * Metre * age;
			var head = at + way * gone + Vector3.Down * fall;
			drawing.Streak( head - now * 0.022f, head, 0.014f * Metre * wide, Color.Lerp( new Color( 1, 0.22f, 0.03f ), new Color( 1, 0.85f, 0.55f ), left ), 7 * left );
		}
		if ( !death ) return;
		if ( Left( 0.3f ) is var r and > 0 ) drawing.Burst( at, Metre * (2.6f - 1.8f * r), bits[2].Turn, Ring, Color.White, 1.5f, r, ramp: true );
		// The machine's own squares and its maker's name, blinking out.
		for ( int i = 0; i < 8; i++ )
		{
			var (way, last, wide, turn) = bits[i];
			if ( age >= last || MathF.Sin( age * 70 + turn ) < -0.2f ) continue;
			drawing.Burst( at + way * 0.09f * MathF.Sqrt( age / last ) + Vector3.Up * age * 0.5f * Metre, 0.16f * Metre * wide, 0, Square, Pale, 2.5f, 1 - age / last );
		}
		if ( age > 0.08f && MathF.Sin( age * 45 ) > -0.3f ) drawing.Burst( at + Vector3.Up * (0.25f + age * 0.4f) * Metre, 0.7f * Metre, 0, Letters, Pale, 2, Left( life ), part: new Vector4( 0, 0.05f, 0.5f, 0.28f ) );
	}

	void Shield( Vector3 at )
	{
		float size = death ? 1.7f * Metre : 0.5f * Metre;
		drawing.Burst( at, size * (1.1f - 0.3f * Left( life )), 0, Dots, Pale, death ? 5 : 4, Left( life ) );
		if ( Left( 0.1f ) is var f and > 0 ) drawing.Burst( at, size * 0.8f, bits[0].Turn, Rays, Pale, 3, f );
		foreach ( var (way, last, wide, turn) in bits )
			if ( age < last && MathF.Sin( age * 80 + turn ) > -0.4f )
				drawing.Burst( at + way * age, (death ? 0.2f : 0.13f) * Metre * wide, 0, Square, Pale, 4, 1 - age / last );
	}

	void Wet( Vector3 at, Color color )
	{
		float size = death ? 1.1f * Metre : 0.36f * Metre;
		int i = 0;
		foreach ( var (way, last, wide, turn) in bits )
		{
			uint shape = (i++ % 3) switch { 0 => Splat, 1 => Speckle, _ => Tuft };
			if ( age >= last ) continue;
			float gone = (1 - MathF.Exp( -5 * age )) / 5, fall = 0.5f * 9.81f * Metre * age * age * 0.6f;
			drawing.Blot( at + way * gone + Vector3.Down * fall, size * wide * (0.45f + 0.55f * MathF.Sqrt( age / last )), turn, shape, color, 1 - age / last );
		}
		if ( kind == HitKind.Gel && Left( 0.1f ) is var f and > 0 ) drawing.Glow( at, size * 1.4f, color, 3 * f, age );
	}
}
