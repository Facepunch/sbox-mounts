namespace Unity;

/// <summary>TextMeshPro text, which it lays out as the game runs, as s&amp;box's own: same size and place, without rich text.</summary>
partial class MapLoader
{
	/// <summary>A rich text colour tag's colour: hex, or one of TextMeshPro's names.</summary>
	static Color? TagColor( string value )
	{
		if ( value.StartsWith( '#' ) )
		{
			var hex = value[1..];
			if ( hex.Length is 3 or 4 ) hex = string.Concat( hex.Select( c => $"{c}{c}" ) );
			if ( hex.Length is not (6 or 8) || !uint.TryParse( hex, System.Globalization.NumberStyles.HexNumber, null, out var v ) ) return null;
			if ( hex.Length == 6 ) v = (v << 8) | 0xff;
			return new Color( (v >> 24) / 255f, ((v >> 16) & 0xff) / 255f, ((v >> 8) & 0xff) / 255f, (v & 0xff) / 255f );
		}
		// TextMeshPro's named colours.
		return value.ToLowerInvariant() switch
		{
			"red" => new Color( 1, 0, 0 ),
			"green" => new Color( 0, 1, 0 ),
			"blue" => new Color( 0, 0, 1 ),
			"white" => Color.White,
			"black" => Color.Black,
			"yellow" => new Color( 1, 1, 0 ),
			"orange" => new Color( 1, 0.5f, 0 ),
			"purple" => new Color( 0.63f, 0.13f, 0.94f ),
			_ => null,
		};
	}

	void AddText( SceneNode node, TextData data, GameObject owner )
	{
		// Rich text tags are dropped, but the first colour and size tag are kept for the whole text,
		// which is how the game uses them (a countdown that reads READY in green, say).
		var color = data.Color;
		var em = data.Size;
		if ( System.Text.RegularExpressions.Regex.Match( data.Text, "<color=\"?([#a-zA-Z0-9]+)\"?>" ) is { Success: true } tint && TagColor( tint.Groups[1].Value ) is { } tagged )
			color = tagged.WithAlpha( tagged.a * color.a );
		if ( System.Text.RegularExpressions.Regex.Match( data.Text, "<size=([0-9.]+)>" ) is { Success: true } sized && float.TryParse( sized.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture, out var points ) )
			em = points;
		var text = System.Text.RegularExpressions.Regex.Replace( data.Text, "<[^>]*>", "" ).Trim();
		if ( text.Length == 0 || Host.IsMarkerText( text ) ) return;
		if ( (data.Style & 16) != 0 ) text = text.ToUpperInvariant();
		else if ( (data.Style & 8) != 0 ) text = text.ToLowerInvariant();

		var (size, pivot) = node.Box() ?? (Vector2.Zero, new Vector2( 0.5f, 0.5f ));
		// Where in its box the text is aligned to: TextMeshPro's left, right, top and bottom flags, or the middle
		float x = (data.Horizontal & 1) != 0 ? -pivot.x * size.x : (data.Horizontal & 4) != 0 ? (1 - pivot.x) * size.x : (0.5f - pivot.x) * size.x;
		float y = (data.Vertical & 256) != 0 ? (1 - pivot.y) * size.y : (data.Vertical & (1024 | 2048)) != 0 ? -pivot.y * size.y : (0.5f - pivot.y) * size.y;
		var go = Place( node, owner, "Text", new Vector3( x, y, 0 ) );
		node.World.TryDecompose( out var transform );

		const float Resolution = 64;
		var renderer = go.AddComponent<TextRenderer>();
		var scope = Sandbox.TextRendering.Scope.Default;
		scope.Text = text;
		scope.FontSize = Resolution;
		scope.TextColor = color;
		scope.FontWeight = (data.Style & 1) != 0 ? 700 : data.Weight;
		renderer.TextScope = scope;
		// TextMeshPro's em is a tenth of its font size, in the object's own units, which are scaled by its height (Unity's Y).
		renderer.Scale = em * 0.1f * Space.Scale * MathF.Abs( transform.Scale.z ) / Resolution;
		renderer.HorizontalAlignment = (data.Horizontal & 1) != 0 ? TextRenderer.HAlignment.Left : (data.Horizontal & 4) != 0 ? TextRenderer.HAlignment.Right : TextRenderer.HAlignment.Center;
		renderer.VerticalAlignment = (data.Vertical & 256) != 0 ? TextRenderer.VAlignment.Top : (data.Vertical & (1024 | 2048)) != 0 ? TextRenderer.VAlignment.Bottom : TextRenderer.VAlignment.Center;
	}
}
