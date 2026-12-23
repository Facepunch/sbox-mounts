namespace Marathon.Game;

/// <summary>
/// Specks adrift in a map's air, round whoever is looking. The speck is the game's own soft glow; how many there
/// are and how they drift is the mount's choice.
/// </summary>
[Title( "Marathon Motes" ), Category( "Marathon" )]
public sealed class MapMotes : Component
{
	const float Metre = GlowDrawing.Metre, Reach = 9 * Metre;

	/// <summary>The map's name in the catalog; its haze gives the colour.</summary>
	[Property] public string Map { get; set; }

	readonly (Vector3 At, Vector3 Way, float Size, float Turn)[] specks = Enumerable.Range( 0, 90 ).Select( _ => (
		new Vector3( System.Random.Shared.Float( 0, 2 * Reach ), System.Random.Shared.Float( 0, 2 * Reach ), System.Random.Shared.Float( 0, 2 * Reach ) ),
		(Vector3.Random * 0.1f + new Vector3( 0.22f, 0.12f, -0.03f )) * Metre, System.Random.Shared.Float( 0.12f, 0.36f ), System.Random.Shared.Float( 0, 6.28f )) ).ToArray();
	readonly List<(Vector3 At, float Size)> near = [];
	GlowDrawing drawing;
	Color color;

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer || MapKind.Of( Map ) is not { } kind ) return;
		color = kind.Look.Haze * (0.25f + 0.35f * MathF.Min( kind.Look.Shade.g, 1 ));
		drawing = new GlowDrawing( Scene.SceneWorld );
	}

	protected override void OnDisabled() { drawing?.Delete(); drawing = null; }

	protected override void OnUpdate()
	{
		if ( drawing is null || Scene.Camera is not { } camera ) return;
		var eye = camera.WorldPosition;
		near.Clear();
		foreach ( var (start, way, size, turn) in specks )
		{
			var p = start + way * Time.Now + Vector3.Up * MathF.Sin( Time.Now * 0.6f + turn ) * 6 - eye;
			// Always the same box round the eye: what leaves on one side comes back on the other.
			p = new Vector3( Wrap( p.x ), Wrap( p.y ), Wrap( p.z ) );
			float far = p.Length;
			// Fades in at the edge of the box and out right before the eye.
			float shown = Math.Clamp( (Reach - far) / (Reach * 0.3f), 0, 1 ) * Math.Clamp( (far - 20) / 40, 0, 1 );
			if ( shown > 0.02f ) near.Add( (eye + p, size * shown) );
		}
		drawing.Begin( eye, eye );
		drawing.Specks( near, color );
		drawing.End();
	}

	static float Wrap( float x ) => x - MathF.Floor( x / (2 * Reach) + 0.5f ) * 2 * Reach;
}
