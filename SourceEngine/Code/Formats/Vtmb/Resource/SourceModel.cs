using System;
using System.IO;

namespace Source1.Vtmb;

internal sealed class SourceModel( Mount mount, string path, (MdlFile Mdl, VtxFile Vtx, PhyFile Physics) source,
	IReadOnlyList<MdlFile> animationBanks )
{
	internal (MdlFile Mdl, VtxFile Vtx, PhyFile Physics) Source { get; } = source;

	/// <summary>The <c>$includemodel</c> banks reachable from the model, depth first, each once.</summary>
	internal IReadOnlyList<MdlFile> AnimationBanks { get; } = animationBanks;

	internal Model Build( string name, ModelBuilder animated = null ) =>
		new SourceModelBuilder( mount, path ).BuildModel( Source.Mdl, Source.Vtx, Source.Physics, AnimationBanks, name, animated );

	/// <summary>A model builder holding every clip the model will carry. Plain managed work, so it may run off the main thread.</summary>
	internal ModelBuilder BuildAnimations() => new SourceModelBuilder( mount, path ).BuildAnimations( Source.Mdl, AnimationBanks );

	internal static SourceModel Read( Mount mount, string filename )
	{
		filename = filename.Replace( '\\', '/' );
		MdlFile mdl;
		using ( var mdlStream = mount.OpenContentFile( filename ) )
			mdl = new MdlFile( mdlStream, mount.RenderTables );

		PhyFile physics = null;
		var phyPath = System.IO.Path.ChangeExtension( filename, ".phy" );
		mount.TryOpenContentFile( phyPath, out var phyStream );
		using ( phyStream )
		{
			if ( phyStream is not null )
			{
				try
				{
					physics = new PhyFile( phyStream, phyPath, mdl.Checksum );
				}
				catch ( Exception e ) when ( e is InvalidDataException or NotSupportedException )
				{
					Log.Trace( $"{filename}: physics was not imported: {e.Message}" );
				}
			}
		}

		var banks = ReadAnimationBanks( mount, filename, mdl );
		if ( mdl.TotalVertices == 0 )
			return new SourceModel( mount, filename, (mdl, null, physics), banks );
		var topology = mount.FindModelTopology( filename )
			?? throw new FileNotFoundException( $"{filename}: no .dx80.vtx or .dx7_2bone.vtx topology was found.", filename );
		using var vtxStream = mount.OpenContentFile( topology );
		var vtx = new VtxFile( vtxStream, mdl, topology );
		if ( vtx.DroppedTriangles > 0 )
			Log.Trace( $"{topology}: dropped {vtx.DroppedTriangles} triangles that reference vertices outside the MDL." );
		return new SourceModel( mount, filename, (mdl, vtx, physics), banks );
	}

	/// <summary>
	/// Walks the include tree depth first, reading each bank once. A model's own sequences come first and
	/// the first model in this order to declare a label owns it, as with the game's sequence lookup.
	/// </summary>
	private static List<MdlFile> ReadAnimationBanks( Mount mount, string filename, MdlFile mdl )
	{
		var banks = new List<MdlFile>();
		var visited = new HashSet<string>( StringComparer.OrdinalIgnoreCase ) { filename };
		Visit( mdl );
		return banks;

		void Visit( MdlFile model )
		{
			foreach ( var include in model.IncludeModels )
			{
				if ( !visited.Add( include ) )
					continue;
				// Most characters include the same few banks; each is read once per mount and shared, since a bank is
				// never changed after it is read. Missing or unreadable banks are remembered as null.
				if ( !mount.AnimationBanks.TryGetValue( include, out var bank ) )
				{
					bank = ReadAnimationBank( mount, filename, include );
					mount.AnimationBanks[include] = bank;
				}
				if ( bank is null )
					continue;
				banks.Add( bank );
				Visit( bank );
			}
		}
	}

	private static MdlFile ReadAnimationBank( Mount mount, string filename, string include )
	{
		mount.TryOpenContentFile( include, out var stream );
		using ( stream )
		{
			if ( stream is null )
			{
				Log.Trace( $"{filename}: animation bank {include} was not found." );
				return null;
			}
			try
			{
				return new MdlFile( stream, null, animationBank: true );
			}
			catch ( InvalidDataException e )
			{
				Log.Trace( $"{filename}: animation bank {include} was not read: {e.Message}" );
				return null;
			}
		}
	}
}
