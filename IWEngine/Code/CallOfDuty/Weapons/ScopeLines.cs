namespace IWEngine.CallOfDuty;

/// <summary>The lines in a scope, which the game draws by itself.</summary>
static class ScopeLines
{
	public static void Draw( Painter painter, Vector2 middle, float half, string kind )
	{
		painter.Fill = Color.Black;
		float thin = MathF.Max( 1, half / 300 ), thick = MathF.Max( 3, half / 60 );
		if ( kind.Equals( "Springfield", StringComparison.OrdinalIgnoreCase ) )
		{
			painter.Rect( new Rect( middle.x - half, middle.y - thin / 2, half * 2, thin ) );
			painter.Rect( new Rect( middle.x - thin / 2, middle.y - half, thin, half * 2 ) );
			return;
		}
		// The german one has a post and two bars
		painter.Rect( new Rect( middle.x - half, middle.y - thick / 2, half * 0.8f, thick ) );
		painter.Rect( new Rect( middle.x + half * 0.2f, middle.y - thick / 2, half * 0.8f, thick ) );
		painter.Rect( new Rect( middle.x - thick / 2, middle.y, thick, half ) );
	}
}
