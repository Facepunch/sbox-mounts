namespace DungeonKeeper2;

/// <summary>
/// Plays a Dungeon Keeper 2 animation. The game's models animate their vertices, so a mounted
/// animation is a model with a morph for each frame after its first, and this blends from one
/// frame's morph to the next.
/// </summary>
[Title( "Dungeon Keeper Vertex Animation" )]
[Category( "Dungeon Keeper 2" )]
[Icon( "animation" )]
public sealed class KeeperVertexAnimation : Component, Component.ExecuteInEditor
{
	/// <summary>The renderer to animate. The one on this object if left empty.</summary>
	[Property] public SkinnedModelRenderer Renderer { get; set; }

	[Property] public float FramesPerSecond { get; set; } = 30f;

	[Property] public bool Loop { get; set; } = true;

	/// <summary>Where the animation is, in frames.</summary>
	[Property] public float Frame { get; set; }

	static readonly List<string> MorphNames = [];

	int _from;
	int _to;

	/// <summary>The morph that moves a model from its first frame to a later one.</summary>
	public static string MorphName( int frame )
	{
		lock ( MorphNames )
		{
			while ( MorphNames.Count <= frame )
				MorphNames.Add( $"frame{MorphNames.Count}" );

			return MorphNames[frame];
		}
	}

	protected override void OnUpdate()
	{
		var renderer = Renderer.IsValid() ? Renderer : GetComponent<SkinnedModelRenderer>();
		if ( !renderer.IsValid() || !renderer.Model.IsValid() )
			return;

		int frameCount = renderer.Model.MorphCount + 1;
		if ( frameCount < 2 )
			return;

		float frame = Frame + Time.Delta * FramesPerSecond;
		frame = Loop ? frame % frameCount : Math.Min( frame, frameCount - 1 );
		if ( frame < 0f ) frame += frameCount;
		Frame = frame;

		int from = Math.Min( (int)frame, frameCount - 1 );
		int to = Loop ? (from + 1) % frameCount : Math.Min( from + 1, frameCount - 1 );
		float blend = frame - from;

		// The first frame is the model as it is, it has no morph
		if ( _from != from && _from != to ) SetWeight( renderer, _from, 0f );
		if ( _to != from && _to != to ) SetWeight( renderer, _to, 0f );

		SetWeight( renderer, from, from == to ? 1f : 1f - blend );
		if ( to != from ) SetWeight( renderer, to, blend );

		_from = from;
		_to = to;
	}

	static void SetWeight( SkinnedModelRenderer renderer, int frame, float weight )
	{
		if ( frame > 0 )
			renderer.Morphs.Set( MorphName( frame ), weight, 0f );
	}
}
