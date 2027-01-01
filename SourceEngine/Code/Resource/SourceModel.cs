using System;

namespace Source1;

internal sealed class SourceModel( SourceGameMount mount, string path, (MdlFile Mdl, VtxFile Vtx, PhyFile Physics) source,
	Transform[] referencePose = null, MdlFile.ImportedAnimations animations = null, Rotation? bindHeading = null )
{
	internal (MdlFile Mdl, VtxFile Vtx, PhyFile Physics) Source { get; } = source;
	internal Transform[] ReferencePose { get; } = referencePose;

	internal Model Build( string name, bool mirrored = false )
	{
		// Procedural helpers deform the authored mesh after animation. Pre-skinning it
		// into the first sequence pose distorts vertices shared by multiple bones.
		var bindPose = Source.Mdl.QuaternionBones.Length > 0 && animations?.Clips.Count > 0 ? null : ReferencePose;
		return new SourceModelBuilder( mount, path, mirrored ).BuildModel( Source.Mdl, Source.Vtx, Source.Physics, name, bindPose, animations: animations, bindHeading: bindPose is null ? bindHeading : null );
	}

	/// <summary>Builds a rigid (unskinned, zero-bone) model suitable for <see cref="SceneModelInstances"/> GPU instancing.</summary>
	internal Model BuildRigid( string name, bool includePhysics = false ) =>
		new SourceModelBuilder( mount, path ).BuildModel( Source.Mdl, Source.Vtx, includePhysics ? Source.Physics : null, name, ReferencePose,
			bindHeading: ReferencePose is null ? bindHeading : null, unskinned: true );

	internal Model BuildStaticProp( string contentRoot, int index, uint flags, bool hdr, bool diskLighting,
		Transform transform, Vector3? lightingOrigin, Func<Vector3, PropLightingState> fallback, SourceMaterialOverrides shadows,
		Dictionary<Material, Material> vertexLitMaterials )
		=> new SourceModelBuilder( mount, path ).CreateStaticPropModel( Source, contentRoot, index, flags, hdr,
			diskLighting, transform, lightingOrigin, fallback, shadows, ReferencePose, vertexLitMaterials, ReferencePose is null ? bindHeading : null );

	// Titanfall (MDL v53): the VVD, VTX and PHY are embedded at the end of the .mdl.
	private static SourceModel ReadRespawn( SourceGameMount mount, string filename, MdlFile mdl, Stream mdlStream, bool readLighting,
		Func<string, Stream> open, Dictionary<string, WeakReference<MdlFile.AnimationFile>> animationFiles )
	{
		Stream Embedded( (int Offset, int Size) range )
		{
			if ( range.Size <= 0 || range.Offset <= 0 || range.Offset > mdlStream.Length - range.Size )
				return null;
			var bytes = new byte[range.Size];
			mdlStream.Position = range.Offset;
			mdlStream.ReadExactly( bytes );
			return new MemoryStream( bytes, false );
		}

		mount.PrepareMaterials( mdl );
		PhyFile physics = null;
		if ( Embedded( mdl.EmbeddedPhy ) is { } phyStream )
		{
			using ( phyStream )
			{
				try
				{
					physics = new PhyFile( phyStream, filename, mdl );
				}
				catch ( Exception e ) when ( e is InvalidDataException or NotSupportedException )
				{
					Log.Trace( $"{filename}: physics was not imported: {e.Message}" );
				}
			}
		}
		// Animated Respawn models store their bind pose Y-up and rely on sequences to stand them up; static props are Z-up.
		Transform[] referencePose = null;
		if ( !mdl.IsStaticProp )
		{
			var upright = Rotation.LookAt( Vector3.Left, Vector3.Forward );
			referencePose = new Transform[mdl.BoneCount];
			for ( var i = 0; i < referencePose.Length; i++ )
			{
				var bone = mdl.Bones[i];
				var local = new Transform( bone.Position, bone.Quaternion );
				referencePose[i] = bone.Parent == -1 ? new Transform( upright * local.Position, upright * local.Rotation ) : local;
			}
		}
		// Most animations live in included models (a grunt includes pete_core, pete_reactions and more).
		MdlFile.ImportedAnimations animations = null;
		if ( animationFiles is not null && !mdl.IsStaticProp )
		{
			try
			{
				animations = mdl.ReadAnimations( mdlStream, filename, open, animationFiles );
			}
			catch ( Exception e ) when ( MdlFile.IsDataError( e ) )
			{
				Log.Trace( $"{filename}: animations were not imported: {e.Message}" );
				animations = new( [], [], [], [], [], [] );
			}
		}
		if ( mdl.TotalVertices == 0 )
			return new SourceModel( mount, filename, (mdl, null, physics), referencePose, animations );
		using var vvdStream = Embedded( mdl.EmbeddedVvd ) ?? throw new InvalidDataException( $"{filename}: model has no embedded vertex data." );
		using var vtxStream = Embedded( mdl.EmbeddedVtx ) ?? throw new InvalidDataException( $"{filename}: model has no embedded mesh data." );
		var vvd = new VvdFile( vvdStream );
		using var vvcStream = Embedded( mdl.EmbeddedVvc );
		if ( vvcStream is not null )
			vvd.ReadVertexColors( vvcStream );
		return new SourceModel( mount, filename, (mdl, new VtxFile( vtxStream, mdl, vvd, readLighting: readLighting ), physics), referencePose, animations );
	}

	internal static SourceModel Read( SourceGameMount mount, string filename, bool readLighting,
		Func<string, Stream> open, Func<string, Stream> tryOpen, Dictionary<string, WeakReference<MdlFile.AnimationFile>> animationFiles )
	{
		filename = filename.Replace( '\\', '/' );
		using var mdlStream = open( filename );
		var mdl = new MdlFile( mdlStream );
		if ( mdl.IsRespawn )
			return ReadRespawn( mount, filename, mdl, mdlStream, readLighting, open, animationFiles );
		PhyFile physics = null;
		try
		{
			var phyPath = Path.ChangeExtension( filename, ".phy" );
			using var own = tryOpen( phyPath );
			if ( own is not null )
				physics = new PhyFile( own, phyPath, mdl );
			else if ( !mdl.IsStaticProp )
			{
				// A model can share the ragdoll of an included animation model.
				foreach ( var include in mdl.ReadIncludedModels( mdlStream ) )
				{
					phyPath = Path.ChangeExtension( include, ".phy" );
					using var shared = tryOpen( phyPath );
					if ( shared is null ) continue;
					var candidate = new PhyFile( shared, phyPath, mdl );
					if ( candidate.Constraints.Count == 0 ) continue;
					physics = candidate;
					break;
				}
			}
		}
		catch ( Exception e ) when ( e is InvalidDataException or NotSupportedException )
		{
			Log.Trace( $"{filename}: physics was not imported: {e.Message}" );
		}
		Transform[] referencePose = null;
		Stream OpenAnimation( string path ) =>
			open( path.StartsWith( "models/", StringComparison.OrdinalIgnoreCase )
				? path : filename[..(filename.LastIndexOf( '/' ) + 1)] + path );
		if ( !mdl.IsStaticProp && (physics is null || physics is { Solids.Count: 1, Constraints.Count: 0 }) )
		{
			try
			{
				referencePose = physics is null
					? mdl.ReadSequenceReferencePose( mdlStream, OpenAnimation )
					: mdl.ReadPhysicsReferencePose( mdlStream, OpenAnimation );
			}
			catch ( Exception e ) when ( e is InvalidDataException or NotSupportedException or FileNotFoundException )
			{
				Log.Trace( $"{filename}: initial model pose is unavailable; authored bind pose retained: {e.Message}" );
			}
		}
		MdlFile.ImportedAnimations animations = null;
		if ( animationFiles is not null )
		{
			try
			{
				animations = mdl.ReadAnimations( mdlStream, filename, open, animationFiles );
			}
			catch ( Exception e ) when ( MdlFile.IsDataError( e ) )
			{
				Log.Trace( $"{filename}: animations were not imported: {e.Message}" );
				animations = new( [], [], [], [], [], [] );
			}
		}
		Rotation? heading = null;
		if ( !mdl.IsStaticProp && mdl.TotalVertices > 0
			&& (referencePose is null || (mdl.QuaternionBones.Length > 0 && animations?.Clips.Count > 0)) )
		{
			try
			{
				var turn = mdl.ReadBindHeading( mdlStream, OpenAnimation );
				if ( turn != Rotation.Identity ) heading = turn;
			}
			catch ( Exception e ) when ( MdlFile.IsDataError( e ) )
			{
				Log.Trace( $"{filename}: initial model heading is unavailable: {e.Message}" );
			}
		}
		if ( mdl.TotalVertices == 0 )
			return new SourceModel( mount, filename, (mdl, null, physics), referencePose, animations );
		using var vvdStream = open( System.IO.Path.ChangeExtension( filename, ".vvd" ) );
		using var vtxStream = tryOpen( System.IO.Path.ChangeExtension( filename, ".dx90.vtx" ) )
			?? open( System.IO.Path.ChangeExtension( filename, ".vtx" ) );
		var vvd = new VvdFile( vvdStream );
		var vtx = mount.HasMixedVtxLayouts
			? VtxFile.ReadMixedLayout( vtxStream, mdl, vvd, readLighting )
			: new VtxFile( vtxStream, mdl, vvd, readLighting: readLighting, topologyHeaders: mount.HasVtxTopology && mdl.Version >= 49 );
		return new SourceModel( mount, filename, (mdl, vtx, physics), referencePose, animations, heading );
	}
}
