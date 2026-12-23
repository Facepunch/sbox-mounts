using System.Text.Json.Nodes;

namespace Marathon;

/// <summary>
/// A map as a scene: its light, its sky and air, places to spawn and a <see cref="Game.MarathonMap"/>, which reads the rest
/// from the packages once the scene is running. s&amp;box's map picker lists it.
/// </summary>
internal sealed class MapSceneLoader( MapKind kind ) : ResourceLoader<MarathonMount>, ITitleProvider, IThumbnailProvider
{
	public string Title => kind.Title;

	Texture _picture;
	/// <summary>The zone's picture from the game's own menus. Kept: the picker only asks for it when it draws the list.</summary>
	public Texture Thumbnail => _picture.IsValid() || Host is null || Application.IsHeadless ? _picture : _picture = Host.LoadTexture( kind.Picture );

	protected override void Shutdown() => _picture = null;

	protected override object Load()
	{
		int count = 0;
		// Every player's copy has to name its objects alike.
		string Id() => new Guid( (int)kind.Tag, 0x4D52, 0x5448, BitConverter.GetBytes( (long)++count ) ).ToString();

		JsonObject Thing( string name, Vector3 at, Rotation turn, string tags, params JsonNode[] components ) => new()
		{
			["__guid"] = Id(),
			["__version"] = 2,
			["Flags"] = 0,
			["Name"] = name,
			["Enabled"] = true,
			["Tags"] = tags,
			["NetworkMode"] = 2,
			["Position"] = Json.ToNode( at ),
			["Rotation"] = Json.ToNode( turn ),
			["Scale"] = "1,1,1",
			["Components"] = new JsonArray( components ),
			["Children"] = new JsonArray(),
		};
		JsonObject Part( string type, params (string Key, JsonNode Value)[] values )
		{
			var part = new JsonObject { ["__type"] = type, ["__guid"] = Id(), ["__enabled"] = true };
			foreach ( var (key, value) in values ) part[key] = value;
			return part;
		}

		const float Metre = MapModels.Metre;
		var look = kind.Look;
		static string Text( Color c ) => FormattableString.Invariant( $"{c.r},{c.g},{c.b},1" );
		// The engine's own atmosphere: it takes its light and its sun from the sun below.
		var sky = JsonValue.Create( "materials/sky/atmosphere_sky.vmat" );
		var things = new List<JsonObject>
		{
			Thing( kind.Title, 0, Rotation.Identity, "world", Part( "Marathon.Game.MarathonMap", ("Map", kind.Id) ) ),
			Thing( "Sun", 0, Rotation.From( 45, 0, 0 ), "light_directional", Part( "Sandbox.DirectionalLight", ("LightColor", Text( look.Sun )), ("Shadows", true), ("FogStrength", 0.35f) ),
				Part( "Sandbox.AmbientLight", ("Color", Text( look.Shade )) ) ),
			Thing( "Sky", 0, Rotation.Identity, "skybox", Part( "Sandbox.SkyBox2D", ("SkyMaterial", sky), ("SkyIndirectLighting", true) ) ),
			Thing( "Air", 0, Rotation.Identity, "",
				Part( "Sandbox.GradientFog", ("Color", Text( look.Far )), ("StartDistance", 15 * Metre), ("EndDistance", look.Clear * Metre), ("FalloffExponent", 0.9f), ("Height", 400 * Metre), ("VerticalFalloffExponent", 1f) ),
				Part( "Sandbox.VolumetricFogVolume", ("Bounds", Json.ToNode( BBox.FromPositionAndSize( 0, 2400 * Metre ) )), ("Color", Text( look.Haze )), ("Strength", look.Thickness), ("FalloffExponent", 1f) ) ),
			Thing( "Motes", 0, Rotation.Identity, "", Part( "Marathon.Game.MapMotes", ("Map", kind.Id) ) ),
			// The players' cameras give way to a map with its own tone mapping. Exposure stays put, so that a map is as
			// bright as it was made: finding its own would undo the night.
			Thing( "Grade", 0, Rotation.Identity, "",
				Part( "Sandbox.PostProcessVolume", ("SceneVolume", Json.ToNode( new Sandbox.Volumes.SceneVolume { Type = Sandbox.Volumes.SceneVolume.VolumeTypes.Infinite } )) ),
				Part( "Sandbox.Tonemapping", ("__version", 3), ("Mode", "ACES"), ("AutoExposureEnabled", false), ("MinimumExposure", 1f), ("MaximumExposure", 1f) ),
				Part( "Sandbox.ColorAdjustments", ("Saturation", look.Vivid) ),
				Part( "Sandbox.Bloom", ("__version", 1), ("Strength", look.Glow), ("Threshold", 1f) ) ),
		};
		foreach ( var (at, yaw) in MarathonMount.MapSpawns( kind ) )
			things.Add( Thing( "Spawn", at, Rotation.FromYaw( yaw ), "", Part( "Sandbox.SpawnPoint" ) ) );
		// Numbers made in code keep their exact type; ones read from text can be read back as any.
		return new SceneFile { GameObjects = things.Select( t => JsonNode.Parse( t.ToJsonString() ).AsObject() ).ToArray(), SceneProperties = new JsonObject() };
	}
}
