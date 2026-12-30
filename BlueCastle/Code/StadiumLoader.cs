using Sandbox;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace BlueCastle;

internal static class StadiumLoader
{
	internal static void Add( GameMount host, GameObject root, MapGeometry markers, Vector3 center )
	{
		using var stream = host.OpenMapFile( "data/models/crowd/spritecrowd.big" );
		var bank = BigArchive.Open( stream );
		var seats = Stadium.Seats( markers ).ToArray();
		var models = new Dictionary<(int Body, int Pose), Model>();
		var batches = new Dictionary<(int Body, int Pose), List<Transform>>();
		string[] source = ["scrdfem1", "scrdmal1", "scrdmal2", "scrdmal3"];
		var prefix = host.Ident + "_stands";

		Model Load( string key, int pose, int style = -1 )
		{
			var bytes = bank[key + ".big"].Read( stream );
			var textures = new MapTextures();
			textures.Add( bank[key + ".tex"].Read( stream ) );
			var label = $"{prefix}_{key}_{pose}";
			var materials = new MapMaterialLoader( label, textures.Read, style );
			var batch = new MapModelLoader();
			var skin = pose == 0 ? null : Stadium.Pose( bytes, bank[$"crwdanm{pose:x}.big"].Read( stream ) );
			foreach ( var mesh in MapGeometry.Read( bytes, false ) ) batch.Add( mesh, Placement.Identity, skin );
			return batch.Build( label, materials, solid: false );
		}

		var chair = Load( "seat", 0 );
		if ( chair is null ) throw new InvalidDataException( "Missing stadium chair." );
		models[(-1, 0)] = chair;
		batches[(-1, 0)] = new();
		var collider = Model.Builder.WithName( prefix + "_rows" );
		var points = new List<Vector3>();
		var indices = new List<int>();

		int[] clips = [1, 2, 5, 3, 4, 6, 7, 8, 9, 1, 10, 11];
		for ( int i = 0; i < seats.Length; i++ )
		{
			var seat = seats[i];
			var foot = seat.Point - center;
			var chairPose = new Transform( foot - Vector3.Up * chair.Bounds.Mins.z, seat.Facing );
			batches[(-1, 0)].Add( chairPose );
			SeatCollision( chairPose, chair.Bounds, points, indices );
			if ( points.Count >= 36000 || i == seats.Length - 1 )
			{
				collider.AddCollisionMesh( points.ToArray(), indices.ToArray() );
				points.Clear();
				indices.Clear();
			}

			if ( seat.Guest < 0 ) continue;
			// Include both seated and standing poses. Standing feet are in
			// front of the pan, seated pelvises line up with the seat back.
			int style = seat.Guest * 3 + (int)((uint)i * 2654435761u >> 12) % 3;
			int pose = clips[style];
			var key = (seat.Guest, pose);
			if ( !batches.TryGetValue( key, out var group ) )
			{
				batches[key] = group = new();
				models[key] = Load( source[seat.Guest], pose, style );
			}
			float offset = pose is 2 or 4 or 5 or 6 or >= 7 ? 15 : -2;
			group.Add( new Transform( foot + seat.Facing.Forward * offset, seat.Facing ) );
		}

		var rows = new GameObject( root, true, "Stadium seating" );
		rows.AddComponent<ModelCollider>().Model = collider.Create();
		foreach ( var (key, group) in batches )
		{
			var section = new GameObject( rows, true, key.Body < 0 ? "Seats" : "Spectators" );
			var visual = section.AddComponent<StandSection>();
			visual.Model = models[key];
			visual.Instances = group.ToArray();
		}
	}

	// Extrude the chair's side profile, keeping the steps and aisles open.
	static void SeatCollision( Transform pose, BBox box, List<Vector3> points, List<int> indices )
	{
		float half = box.Size.y * 0.49f;
		float back = box.Mins.x, front = box.Maxs.x;
		Span<Vector3> profile = stackalloc Vector3[]
		{
			new( back, -half, box.Mins.z ), new( front, -half, box.Mins.z ), new( front, -half, -1.55f ),
			new( -5.25f, -half, -1.55f ), new( -11.5f, -half, box.Maxs.z ), new( back, -half, box.Maxs.z )
		};
		int start = points.Count;
		foreach ( var p in profile ) points.Add( pose.PointToWorld( p ) );
		foreach ( var p in profile ) points.Add( pose.PointToWorld( p.WithY( half ) ) );
		for ( int j = 0; j < 6; j++ )
		{
			int a = start + j, b = start + (j + 1) % 6;
			indices.Add( a ); indices.Add( a + 6 ); indices.Add( b );
			indices.Add( b ); indices.Add( a + 6 ); indices.Add( b + 6 );
			if ( j is 0 or 5 ) continue;
			indices.Add( start ); indices.Add( a ); indices.Add( b );
			indices.Add( start + 6 ); indices.Add( b + 6 ); indices.Add( a + 6 );
		}
	}
}

[Hide]
public sealed class StandSection : Component, Component.ExecuteInEditor
{
	[Property] public Model Model { get; set; }
	[Property] public Transform[] Instances { get; set; }

	SceneCustomObject section;
	Transform last;
	Transform[] placed;

	protected override void OnPreRender()
	{
		if ( !Graphics.IsAvailable || !Model.IsValid() || Instances is not { Length: > 0 } ) return;
		if ( section.IsValid() && WorldTransform == last ) return;
		section ??= new SceneCustomObject( Scene.SceneWorld ) { RenderOverride = Render };
		last = WorldTransform;
		placed = new Transform[Instances.Length];
		for ( int i = 0; i < placed.Length; i++ ) placed[i] = last.ToWorld( Instances[i] );
		section.Bounds = BBox.FromPoints( placed.Select( x => x.Position ).ToArray() ).Grow( 110 );
	}

	void Render( SceneObject obj )
	{
		for ( int i = 0; i < placed.Length; i += 800 )
			Graphics.DrawModelInstanced( Model, placed.AsSpan( i, Math.Min( 800, placed.Length - i ) ), obj.Attributes );
	}

	protected override void OnDisabled()
	{
		section?.Delete();
		section = null;
		placed = null;
	}
}
