using Doom.Wad;
using Sandbox.Rendering;
using System;

namespace Doom;

public sealed class ComputerAreaMap : Component
{
	[ConVar( "doom.areamap", ConVarFlags.Saved )] private static bool ShowMap { get; set; } = true;
	private const int Pixels = 512;
	private Texture chart;
	private MapInstance instance;
	private Vector2 center;
	private float scale;

	protected override void OnStart()
	{
		if ( Application.IsHeadless || IsProxy ) return;
		instance = Scene.GetAll<MapInstance>().FirstOrDefault( m => m.UseMapFromLaunch && m.IsLoaded );
		var path = instance.IsValid() ? instance.MapName : Scene.Source?.ResourcePath;
		if ( path?.StartsWith( "mount://doom/", StringComparison.OrdinalIgnoreCase ) != true
			|| Sandbox.Mounting.Directory.Get( "doom" )?.GetByPath( path ) is not MapLoader loader ) return;

		var vertices = loader.Map.Vertexes;
		if ( vertices.Count == 0 ) return;
		float left = vertices.Min( v => v.X ), right = vertices.Max( v => v.X );
		float bottom = vertices.Min( v => v.Y ), top = vertices.Max( v => v.Y );
		center = new( (left + right) / 2, (bottom + top) / 2 );
		scale = 0.96f / MathF.Max( 1, MathF.Max( right - left, top - bottom ) );
		using var bitmap = new Bitmap( Pixels, Pixels );
		bitmap.Clear( Color.Black.WithAlpha( 0.8f ) );
		bitmap.SetPen( Color.Gray, 2 );
		foreach ( var line in loader.Map.Linedefs )
		{
			if ( line.Has( LinedefFlags.DontDraw ) ) continue;
			var a = vertices[line.StartVertex];
			var b = vertices[line.EndVertex];
			bitmap.DrawLine( Project( a.X, a.Y ) * Pixels, Project( b.X, b.Y ) * Pixels );
		}
		chart = bitmap.ToTexture();
	}

	private Vector2 Project( float x, float y ) => new( 0.5f + (x - center.x) * scale, 0.5f - (y - center.y) * scale );

	protected override void OnPreRender()
	{
		if ( !ShowMap || chart is null || Scene.Camera is not { IsValid: true } camera || GetComponent<PlayerController>() is not { } player ) return;
		using var painter = camera.BeginHud();
		float size = MathF.Min( painter.Bounds.Width, painter.Bounds.Height ) * 0.3f;
		var origin = new Vector2( 12, 12 );
		painter.Texture( chart, new Rect( origin, new Vector2( size ) ), Color.White );
		var pos = instance.IsValid() ? instance.WorldTransform.PointToLocal( WorldPosition ) : WorldPosition;
		var point = origin + size * Project( pos.x / GameMount.WorldUnitsPerMapUnit, pos.y / GameMount.WorldUnitsPerMapUnit );
		var facing = Rotation.FromYaw( player.EyeAngles.yaw );
		if ( instance.IsValid() ) facing = instance.WorldRotation.Inverse * facing;
		var forward = new Vector2( facing.Forward.x, -facing.Forward.y ).Normal;
		var side = new Vector2( -forward.y, forward.x );
		painter.Fill = Color.White;
		painter.Triangle( point + forward * 5, point - forward * 3 + side * 3, point - forward * 3 - side * 3 );
	}

	protected override void OnDestroy() => chart?.Dispose();
}
