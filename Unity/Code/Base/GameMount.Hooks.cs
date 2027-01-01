namespace Unity;

/// <summary>What a game's mount can change about its maps, for games that build levels or set their look at runtime.</summary>
partial class GameMount
{
	/// <summary>Whether a prefab is a room that levels are put together from at runtime, to open as a map of its own.</summary>
	internal virtual bool IsRoom( SceneNode root ) => false;
	/// <summary>Prefabs the game puts at a node as it builds a level, such as the door between two rooms, which the level's file doesn't hold.</summary>
	internal virtual IEnumerable<ObjectRef> SpawnedAt( SceneNode node ) => [];
	/// <summary>Whether a node shows: it does if it's active, unless the game's code turns it on or off as it builds a level.</summary>
	internal virtual bool IsShown( SceneNode node ) => node.IsActive;

	/// <summary>Plain boxes hiding a seam the game covers by what's next to it: centre and size in the node's space, and colour.</summary>
	internal virtual IEnumerable<(Vector3 Center, Vector3 Size, Color Color)> FillersAt( SceneNode node ) => [];
	/// <summary>Whether an object only shows where the game puts something else at runtime.</summary>
	internal virtual bool IsPlaceholder( SceneNode node ) => false;
	/// <summary>Whether a particle system only plays when the game's code starts it, for an event, even if it plays on awake.</summary>
	internal virtual bool IsEventEffect( SceneNode node ) => false;
	/// <summary>Text the game only shows its developers.</summary>
	internal virtual bool IsMarkerText( string text ) => false;
	/// <summary>Sounds a room map is heard with everywhere, not from any place in it, such as the game's music or its zone's ambience.</summary>
	internal virtual IEnumerable<Ambience> AmbienceOf( SceneNode room ) => [];

	/// <summary>What a game script does that a map needs, once all is placed. <paramref name="place"/> makes its object.</summary>
	internal virtual void AddScript( SceneNode node, ScriptData script, Func<GameObject> place, IReadOnlyDictionary<ObjectRef, SoundPointComponent[]> sounds ) { }

	/// <summary>
	/// How much brighter or darker a map's lights are than Unity's. High definition lights are in physical units, for a
	/// camera that adapts its exposure.
	/// </summary>
	internal virtual float LightScale( string map ) => 1;
	/// <summary>The light everywhere in a map, given its scene's settings.</summary>
	internal virtual Color Ambient( RenderSettingsData settings, string map ) => new( settings.Ambient.x, settings.Ambient.y, settings.Ambient.z );

	/// <summary>
	/// Exponential fog in place of the scene's: its colour, the metres that hide all but 1/e, the sky's distance, how far it's
	/// volumetric (zero for none) and its anisotropy. Null keeps the scene's.
	/// </summary>
	internal virtual (Color Color, float MeanFreePath, float SkyDistance, float VolumetricDistance, float Anisotropy)? Fog( string map ) => null;
	/// <summary>High definition colour grading for a map. Null grades nothing.</summary>
	internal virtual Grading Grading( string map ) => null;

	/// <summary>How a map is tonemapped after grading, at a fixed exposure. None leaves an ungraded map to s&amp;box's.</summary>
	internal virtual Tonemap Tonemapping( string map ) => Tonemap.None;

	/// <summary>How bright a nit of high definition emission is on screen, as <see cref="LightScale"/> is for lights. Null
	/// draws emission as bright as its colour was picked.</summary>
	internal virtual float? EmissionScale => null;
	/// <summary>How bright a map's reflection probes are, times their own intensity, as <see cref="LightScale"/> is for lights.</summary>
	internal virtual float ProbeScale( string map ) => 1;

	/// <summary>A map's baked light probes, to light what Unity lightmaps, and where its level was when baked, in metres.</summary>
	internal virtual (ObjectRef Probes, Vector3 Origin)? LightProbes( SerializedFile level, string map ) => null;

	/// <summary>How much of a map's image the camera's bloom blurs in and how far it spreads, from zero to one, and how bright
	/// a colour must be to bloom, with the softness of that cutoff. Null for none.</summary>
	internal virtual (float Strength, float Scatter, float Threshold, float SoftKnee)? Bloom( string map ) => null;

	/// <summary>A vignette: intensity, smoothness and roundness, whether it's round on screen, its centre and colour.</summary>
	internal virtual (float Intensity, float Smoothness, float Roundness, bool Rounded, Vector2 Center, Color Color)? Vignette( string map ) => null;

	/// <summary>Screen space ambient occlusion: intensity and radius in metres. Unlike HDRP's, it only darkens indirect light.</summary>
	internal virtual (float Intensity, float Radius)? AmbientOcclusion => null;

	/// <summary>
	/// How a decal shader colours a texture it reads as something else: its tiling, a pixel's colour from the tiled and untiled
	/// texture, and how much its tiled normal map is steepened. Null draws the texture as it is.
	/// </summary>
	internal virtual (Vector2 Tiling, Func<Color32, Color32, Color32> Color, float Bumpiness)? DecalColor( MaterialData material ) => null;
	/// <summary>The shader for materials that use Unity's own shaders, which a game can swap for one that does more.</summary>
	internal virtual string StandardShader => "shaders/unity/standard.shader";
	/// <summary>Whether a texture parameter of the game's own shaders is read as a colour (<c>[Srgb]</c>), so textures in it are decoded to match.</summary>
	internal virtual bool IsColorSlot( string name ) => false;
	/// <summary>How a particle system's material looks. Games whose particle shaders do something of their own adjust it here.</summary>
	internal virtual ParticleLook ParticleLook( MaterialData data ) => Unity.ParticleLook.From( data, ShaderName( data.Shader ) );
}
