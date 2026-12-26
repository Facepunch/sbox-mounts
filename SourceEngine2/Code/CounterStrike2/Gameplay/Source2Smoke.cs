using System.Collections.Generic;
using System.Linq;
using Sandbox;
using System;

namespace SourceEngine2.CounterStrike2;

public sealed class Source2Smoke : Component
{
	private const int Width = 12;
	private const int Height = 9;

	[Property] public float Duration { get; set; } = 18;
	[Property] public float Radius { get; set; } = 155;
	[Property] public Texture Puff { get; set; }

	private readonly List<(SpriteRenderer Sprite, Vector3 Target, Color Color, float Size)> puffs = [];
	private readonly List<(Vector3 From, Vector3 To, float Radius, float Life, TimeSince Age)> holes = [];
	private TimeSince started;

	public static void Clear( Scene scene, Vector3 from, Vector3 to, float radius, float life )
	{
		foreach ( var smoke in scene.GetAllComponents<Source2Smoke>() )
			smoke.holes.Add( (from, to, radius, life, 0) );
	}

	protected override void OnStart()
	{
		started = 0;
		Fill();
		Grow();
	}

	protected override void OnUpdate() => Grow();

	private void Fill()
	{
		if ( Puff is null )
			return;

		var cell = Radius * 2.5f / Width;
		var extent = new Vector3( 1, 1, 0.72f ) * Radius;
		var middle = WorldPosition + Vector3.Up * (extent.z * 0.65f);
		var corner = WorldPosition + Vector3.Up * (Radius * 0.47f) - new Vector3( Width, Width, Height ) * (cell * 0.5f);
		var sprite = Sprite.FromTextures( new List<Texture> { Puff }, 1 );

		var sun = Scene.GetAllComponents<DirectionalLight>().FirstOrDefault();
		var visited = new HashSet<Vector3Int>();
		var open = new Queue<Vector3Int>();
		var start = WorldPosition + Vector3.Up * 8;
		var local = (start - corner) / cell;
		Visit( new Vector3Int( (int)local.x, (int)local.y, (int)local.z ), start );

		Vector3Int[] steps = [new( 1, 0, 0 ), new( -1, 0, 0 ), new( 0, 1, 0 ), new( 0, -1, 0 ), new( 0, 0, 1 ), new( 0, 0, -1 )];
		while ( open.TryDequeue( out var at ) )
		{
			foreach ( var step in steps )
				Visit( at + step, Center( at ) );
		}

		Vector3 Center( Vector3Int at ) => corner + new Vector3( at.x + 0.5f, at.y + 0.5f, at.z + 0.5f ) * cell;

		void Visit( Vector3Int at, Vector3 from )
		{
			if ( at.x < 0 || at.y < 0 || at.z < 0 || at.x >= Width || at.y >= Width || at.z >= Height || visited.Contains( at ) )
				return;

			var center = Center( at );
			var offset = center - middle;
			if ( new Vector3( offset.x / extent.x, offset.y / extent.y, offset.z / extent.z ).Length > 1
				|| Scene.Trace.Ray( from, center ).WithoutTags( "player", "debris" ).Run().Hit )
				return;

			visited.Add( at );
			open.Enqueue( at );

			var renderer = new GameObject( GameObject, true, "Puff" ) { Flags = GameObjectFlags.NotSaved }.AddComponent<SpriteRenderer>();
			renderer.Sprite = sprite;
			renderer.Lighting = true;
			renderer.IsSorted = true;
			renderer.DepthFeather = 24;

			var shade = 0.55f + 0.2f * (offset.z / extent.z * 0.5f + 0.5f) + Random.Shared.Float( -0.03f, 0.03f );
			var jitter = new Vector3( Random.Shared.Float( -1, 1 ), Random.Shared.Float( -1, 1 ), Random.Shared.Float( -1, 1 ) ) * (cell * 0.2f);
			if ( sun.IsValid() && Scene.Trace.Ray( center, center - sun.WorldRotation.Forward * 20000 ).WithoutTags( "player", "debris", "sky", "skybox" ).Run().Hit )
				shade *= 0.6f;

			puffs.Add( (renderer, center + jitter, new Color( shade, shade, shade * 1.03f ), cell * Random.Shared.Float( 2.3f, 2.9f )) );
		}
	}

	private void Grow()
	{
		var grown = 1 - MathF.Pow( 1 - ((float)started / 1.2f).Clamp( 0, 1 ), 3 );
		var fade = ((Duration - (float)started) / 2.5f).Clamp( 0, 1 );
		holes.RemoveAll( x => x.Age > x.Life );
		for ( var i = 0; i < puffs.Count; i++ )
		{
			var (sprite, target, color, size) = puffs[i];
			if ( !sprite.IsValid() )
				continue;

			var drift = new Vector3( MathF.Sin( Time.Now * 0.5f + i ), MathF.Cos( Time.Now * 0.4f + i * 1.7f ), MathF.Sin( Time.Now * 0.3f + i * 0.6f ) ) * 4;
			var position = Vector3.Lerp( WorldPosition, target, grown ) + drift;
			var (open, push) = Opening( position );
			sprite.WorldPosition = position + push * (open * 24);
			sprite.Size = size * MathF.Max( grown, 0.2f ) * (1 - open * 0.6f);
			sprite.Color = color.WithAlpha( 0.9f * fade * (1 - open) );
		}
	}

	private (float Open, Vector3 Push) Opening( Vector3 position )
	{
		var open = 0f;
		var push = Vector3.Zero;
		foreach ( var hole in holes )
		{
			var line = hole.To - hole.From;
			var along = (Vector3.Dot( position - hole.From, line ) / MathF.Max( line.LengthSquared, 1 )).Clamp( 0, 1 );
			var away = position - (hole.From + line * along);
			var amount = ((1 - away.Length / hole.Radius) * 2).Clamp( 0, 1 ) * ((1 - (float)hole.Age / hole.Life) * 2).Clamp( 0, 1 );
			if ( amount > open )
				(open, push) = (amount, away.Normal);
		}

		return (open, push);
	}
}
