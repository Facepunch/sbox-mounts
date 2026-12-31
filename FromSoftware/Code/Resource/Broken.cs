using System;
using Sandbox.ModelEditor.Nodes;

namespace FromSoftware;

/// <summary>
/// An object in pieces. The game has a second model of everything that breaks, with a bone and a solid shape for each piece.
/// </summary>
class BrokenLoader( string file, string[] textureFolders ) : ResourceLoader<GameMount>
{
	public const string Suffix = "_broken";

	const string ModelEnd = "_1.flver", ShapesEnd = "_1.hkx";

	/// <summary>How long the pieces lie there, in seconds.</summary>
	const float LyingTime = 10;

	public static bool Exists( ArchiveData data ) =>
		Bnd3.IsBnd3( data ) && Bnd3.Read( data ) is var files && files.Any( x => HasEnd( x, ModelEnd ) ) && files.Any( x => HasEnd( x, ShapesEnd ) );

	static bool HasEnd( Bnd3.Entry entry, string end ) => entry.Name.EndsWith( end, StringComparison.OrdinalIgnoreCase );

	/// <summary>Lets the engine break a model that is still whole.</summary>
	public static void AddTo( ModelBuilder builder, string pieces ) => builder
		.WithData( new ModelPropData { Health = 1 } )
		.WithData( new[] { new ModelBreakPiece { PieceName = "pieces", Model = pieces, CollisionTags = "", FadeTime = LyingTime, IsClientOnly = true } } );

	protected override object Load()
	{
		using var data = Host.OpenArchive( file );
		var files = Bnd3.Read( data );
		var entry = files.First( x => HasEnd( x, ModelEnd ) );
		var model = Flver.Read( data, entry.Offset, entry.Size );
		entry = files.First( x => HasEnd( x, ShapesEnd ) );

		// Some were made from another object and kept the names of its bones, so only their ends count: o7670_01
		var bodies = HavokCollision.Read( data.Slice( entry.Offset, entry.Size ).ToArray() ).Where( x => x.Hulls.Count > 0 || x.Vertices.Count > 0 ).DistinctBy( x => EndOf( x.Name ) ).ToArray();
		var pieces = model.Bones.Select( x => Array.FindIndex( bodies, y => EndOf( y.Name ) == EndOf( x.Name ) ) ).ToArray();

		// Everything is already in place, so all bones are in the middle
		var builder = Model.Builder.WithName( Path );
		foreach ( var body in bodies )
		{
			var corners = body.Hulls.SelectMany( x => x ).Concat( body.Vertices ).ToArray();
			builder.AddBone( body.Name, Vector3.Zero, Rotation.Identity, BBox.FromPoints( corners ) );
			var solid = builder.AddBody( Shapes.Weight( body.Hulls.Append( body.Vertices ) ), boneName: body.Name ).SetBindPose( Transform.Zero );
			foreach ( var hull in body.Hulls ) solid.AddHull( Shapes.Hull( hull ).ToArray() );
			if ( body.Vertices.Count > 0 ) solid.AddHull( Shapes.Hull( body.Vertices ).ToArray() );
		}

		// What has no shape goes with the first piece
		var bones = pieces.Select( x => (byte)Math.Max( 0, x ) ).ToArray();
		var meshes = model.Meshes.Select( x => x.Vertices.Select( y => ModelMeshes.Convert( y, bones ) ).ToArray() ).ToArray();
		ModelMeshes.Add( builder, model, new MaterialLibrary( Host, Path, textureFolders ), meshes );
		return builder.Create().KeepMaterials();
	}

	static string EndOf( string name ) => name[(name.LastIndexOf( '_' ) + 1)..];
}
