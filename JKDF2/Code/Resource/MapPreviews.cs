namespace SithEngine;

/// <summary>
/// Hand-placed viewpoints for map thumbnails. Each becomes a GameObject tagged <c>map_preview</c>,
/// which the engine's thumbnail generator uses in place of the first spawn point.
/// </summary>
internal static class JklMapPreviews
{
	/// <summary>Scale the positions below were authored at.</summary>
	private const float AuthoredUnitScale = 400f;

	private static (Vector3 Position, Angles Angles)? Find( string mapName ) => mapName?.ToLowerInvariant() switch
	{
		"01narshadda" => (new Vector3( -2186.4f, 4171.1f, -431.6f ), new Angles( 9.8f, -17.2f, 0f )),
		"02narshadda" => (new Vector3( -4960.3f, -3545.7f, 1280.4f ), new Angles( 3.1f, -82f, 0f )),
		"03katarn" => (new Vector3( 3085.7f, -783f, 372.7f ), new Angles( 7.9f, 19f, 0f )),
		"04escapehouse" => (new Vector3( 2502.6f, -1353.5f, -381.7f ), new Angles( 11.7f, -66f, 0f )),
		"06abarons" => (new Vector3( 15293.1f, -8271.5f, 715.1f ), new Angles( 20.1f, 46f, 0f )),
		"06bbarons" => (new Vector3( 13130.6f, -18078.5f, 1328f ), new Angles( -0.3f, -82.6f, 0f )),
		"07yun" => (new Vector3( -422.8f, 752.8f, 35.9f ), new Angles( 4.3f, 1.5f, 0f )),
		"08escape88" => (new Vector3( 25199.1f, -20276.1f, 14551.8f ), new Angles( -1.5f, 14.6f, 0f )),
		"09fuelstation" => (new Vector3( 362.5f, -12198.5f, -2389.4f ), new Angles( 2.2f, -162.9f, 0f )),
		"10cargo" => (new Vector3( -514f, 1027.1f, -782.2f ), new Angles( 46.9f, 24.9f, 0f )),
		"11gorc" => (new Vector3( 4521.6f, 145.9f, -108.5f ), new Angles( 0.4f, -10.2f, 0f )),
		"12escape" => (new Vector3( 493.2f, 302.5f, -1910.1f ), new Angles( 6.5f, -111.6f, 0f )),
		"14tower" => (new Vector3( -4147.9f, -786.5f, 1584.7f ), new Angles( 13.3f, -26.3f, 0f )),
		"15maw" => (new Vector3( -2343.8f, -15472f, 11474.7f ), new Angles( 6.2f, -149.1f, 0f )),
		"16aescapeship" => (new Vector3( 1791.3f, -2877.5f, -6436.8f ), new Angles( 41.1f, -135.4f, 0f )),
		"16bescapeship" => (new Vector3( -854.5f, -1707.5f, -4780.6f ), new Angles( 9.9f, -89.4f, 0f )),
		"17asarris" => (new Vector3( -414f, -1046f, 814.9f ), new Angles( 3.9f, 32.7f, 0f )),
		"17bsarris" => (new Vector3( -1189.3f, -1026.9f, 11.5f ), new Angles( 11.3f, 69.1f, 0f )),
		"18ascend" => (new Vector3( -4366.9f, -536.2f, -3273f ), new Angles( -38.9f, 44.9f, 0f )),
		"19a" => (new Vector3( -1010.6f, -110.1f, -2722.2f ), new Angles( -7.4f, -15.3f, 0f )),
		"19b" => (new Vector3( -523f, 426.3f, -8826.6f ), new Angles( 15f, -57.1f, 0f )),
		"20aboc" => (new Vector3( -733.7f, -54.3f, -58.8f ), new Angles( 5f, 25.5f, 0f )),
		"20bboc" => (new Vector3( -573.8f, -37f, -74.5f ), new Angles( 7.9f, 32.3f, 0f )),
		"21ajerec" => (new Vector3( -339.2f, -8.7f, -1447.7f ), new Angles( 7.6f, 33.3f, 0f )),
		"21bjerec" => (new Vector3( -339.8f, -6.8f, -1448.5f ), new Angles( 11.1f, 17.8f, 0f )),
		"c1" => (new Vector3( -323.6f, -539f, 296.8f ), new Angles( 13.3f, 50.1f, 0f )),
		"c2" => (new Vector3( -1535.3f, 197.7f, 538f ), new Angles( 22.1f, -28.2f, 0f )),
		"c3" => (new Vector3( -1104.3f, 1957.4f, -484.6f ), new Angles( 2.4f, 3f, 0f )),
		"m2" => (new Vector3( -791.4f, 3011.2f, 92.4f ), new Angles( 7.3f, -79.6f, 0f )),
		"m4" => (new Vector3( -482.1f, -729.2f, -1352.6f ), new Angles( 15.8f, 36.6f, 0f )),
		"m5" => (new Vector3( 247f, 450.4f, -230f ), new Angles( 17.2f, -128.6f, 0f )),
		"m10" => (new Vector3( 352f, -881.2f, 520.1f ), new Angles( 19f, 118.1f, 0f )),
		"m_boss15" => (new Vector3( -121.7f, -16098.5f, 11785.2f ), new Angles( 35.7f, 35.6f, 0f )),
		"m_boss17" => (new Vector3( -1808.6f, 354.4f, 657f ), new Angles( 22.6f, -41.8f, 0f )),
		_ => null,
	};

	public static void Spawn( string mapName, float unitScale, GameObject root )
	{
		if ( Find( mapName ) is not { } view )
			return;

		var go = new GameObject( true, "Map Preview" ) { Parent = root };
		go.WorldPosition = view.Position * (unitScale / AuthoredUnitScale);
		go.WorldRotation = view.Angles;
		go.Tags.Add( "map_preview" );
	}
}
