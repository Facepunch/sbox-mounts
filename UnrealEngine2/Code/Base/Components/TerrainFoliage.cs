using Sandbox;
using System;

namespace UnrealEngine2.Base;

[Hide]
public sealed class TerrainFoliage : Component
{
	[Property] public Model Model { get; set; }
	[Property] public Transform[] Instances { get; set; }
	[Property] public Vector2 Fade { get; set; }
	[Property] public Color32[] Lighting { get; set; }

	SceneCustomObject batch;
	Transform[] placed;
	Texture lightmap;
	Transform lastTransform;

	protected override void OnPreRender()
	{
		if ( !Graphics.IsAvailable || !Model.IsValid() || Instances is not { Length: > 0 } ) return;
		if ( batch.IsValid() && lastTransform == WorldTransform ) return;
		batch ??= new SceneCustomObject( Scene.SceneWorld ) { RenderOverride = Draw };
		lastTransform = WorldTransform;
		placed = new Transform[Instances.Length];
		if ( lightmap is null && Lighting?.Length == Instances.Length )
		{
			int width = Math.Min( Lighting.Length, 256 );
			int height = (Lighting.Length + width - 1) / width;
			var texels = new Color32[width * height];
			Lighting.CopyTo( texels, 0 );
			lightmap = Texture.Create( width, height, ImageFormat.RGBA8888 ).WithData( texels.AsSpan() ).WithStaticUsage().Finish();
			batch.Attributes.Set( "PlantLighting", lightmap );
			batch.Attributes.Set( "PlantFade", Fade );
		}
		for ( int i = 0; i < placed.Length; i++ ) placed[i] = lastTransform.ToWorld( Instances[i] );
		var bounds = Model.Bounds.Transform( placed[0] );
		for ( int i = 1; i < placed.Length; i++ ) bounds = bounds.AddBBox( Model.Bounds.Transform( placed[i] ) );
		batch.Bounds = bounds;
	}

	void Draw( SceneObject obj )
	{
		if ( obj.Bounds.ClosestPoint( Graphics.CameraPosition ).DistanceSquared( Graphics.CameraPosition ) > Fade.y * Fade.y ) return;
		Graphics.DrawModelInstanced( Model, placed, obj.Attributes );
	}

	protected override void OnDisabled()
	{
		batch?.Delete();
		batch = null;
		lightmap?.Dispose();
		lightmap = null;
		placed = null;
	}
}
