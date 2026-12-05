using System;

namespace Source1;

internal sealed partial class SourceModelBuilder
{
	private void AddMetadata( ModelBuilder builder, MdlFile metadata, string[] boneNames, BBox viewBounds )
	{
		if ( metadata.FlexRules is { } flexRules ) builder.WithData( flexRules );
		var hull = GetHullBounds( metadata );
		builder.WithHullBounds( hull );
		// Model.Bounds exposes the mesh bounds. Preserve a distinct gameplay hull for entity sweeps.
		if ( metadata.TotalVertices == 0 || hull != viewBounds )
			builder.WithData( new EntityHull { Bounds = hull } );
		builder.WithEyePosition( metadata.EyePosition );
		var attachmentIndex = 0;
		foreach ( var attachment in metadata.Attachments )
		{
			var name = metadata.GetAttachmentName( attachmentIndex++ );
			if ( attachment.LocalBone < 0 || attachment.LocalBone >= boneNames.Length )
				throw new InvalidDataException( $"MDL attachment '{name}' references an invalid bone." );
			var transform = GetAttachmentTransform( attachment.Local );
			builder.AddAttachment( name, transform.Position, transform.Rotation, boneNames[attachment.LocalBone] );
			if ( (attachment.Flags & 1) != 0 )
				Log.Trace( $"{FullPath}: world-aligned attachment '{name}' is imported with its authored local orientation." );
		}
	}

	private static Transform GetAttachmentTransform( MdlFile.Matrix3x4 matrix )
	{
		var forward = new Vector3( matrix.M11, matrix.M21, matrix.M31 );
		var up = new Vector3( matrix.M13, matrix.M23, matrix.M33 );
		var cross = Vector3.Cross( forward, up );
		if ( !float.IsFinite( cross.LengthSquared ) )
			throw new InvalidDataException( "Invalid MDL attachment orientation." );
		// Some compiled attachments (e.g. Titanfall titans) carry a zero basis; the engine treats them as unrotated.
		var rotation = cross.LengthSquared < 1e-12f ? Rotation.Identity : Rotation.LookAt( forward, up );
		var transform = new Transform( new Vector3( matrix.M14, matrix.M24, matrix.M34 ), rotation );
		if ( !transform.IsValid )
			throw new InvalidDataException( "Invalid MDL attachment transform." );
		return transform;
	}

	/// <summary>
	/// How many choices of each body part the model keeps. The engine holds 64 across all of them, so a model with more,
	/// such as Day of Infamy's soldiers with their unit decals and ranks, gives up the last choices of its largest parts first.
	/// </summary>
	internal static int[] BodyGroupChoiceLimits( MdlFile mdl )
	{
		var limits = new int[mdl.BodyPartCount];
		long total = 0;
		for ( var part = 0; part < limits.Length; part++ )
			total += limits[part] = mdl.GetBodyPart( part ).NumModels;
		while ( total > 64 )
		{
			var largest = Array.IndexOf( limits, limits.Max() );
			if ( limits[largest] <= 1 )
				throw new NotSupportedException( $"MDL has {mdl.BodyPartCount} body parts; the engine supports 64 bodygroup choices." );
			limits[largest]--;
			total--;
		}
		return limits;
	}

	private static string[] AddBodyGroups( ModelBuilder builder, MdlFile mdl )
	{
		var limits = BodyGroupChoiceLimits( mdl );
		var names = new string[mdl.BodyPartCount];
		var usedNames = new HashSet<string>( StringComparer.Ordinal );
		for ( var part = 0; part < names.Length; part++ )
		{
			var sourceName = mdl.GetBodyPartName( part );
			if ( string.IsNullOrWhiteSpace( sourceName ) )
				sourceName = $"bodypart_{part}";
			var name = sourceName;
			for ( var suffix = 1; !usedNames.Add( name ); suffix++ )
				name = $"{sourceName}_{suffix}";
			names[part] = name;

			// Register blank alternatives too, so choice zero remains the authored default.
			for ( var choice = 0; choice < limits[part]; choice++ )
				builder.AddMesh( null, name, choice );
		}
		return names;
	}

	private BBox GetViewBounds( MdlFile mdl, VtxFile vtx, VertexTransform[] skinTransforms )
	{
		ValidateBounds( mdl.ViewMin, mdl.ViewMax );
		if ( mdl.ViewMin != Vector3.Zero || mdl.ViewMax != Vector3.Zero )
			return new BBox( mdl.ViewMin, mdl.ViewMax );

		var hull = GetHullBounds( mdl );
		// Respawn characters ship without view or hull bounds; size them from their bind-pose vertices.
		if ( hull.Size == Vector3.Zero && vtx is { Vertices.Length: > 0 } )
		{
			BBox? bounds = null;
			foreach ( var vertex in vtx.Vertices.Span )
			{
				var position = skinTransforms is null ? vertex.Position
					: GetVertexTransform( vertex.BoneWeights, skinTransforms ).Point( vertex.Position );
				bounds = bounds?.AddPoint( position ) ?? new BBox( position, position );
			}
			return bounds.Value;
		}
		return hull;
	}

	private BBox GetHullBounds( MdlFile mdl )
	{
		if ( mdl.TotalVertices == 0 && mdl.HullMin == new Vector3( 9999 ) && mdl.HullMax == new Vector3( -9999 ) )
		{
			Log.Trace( $"{FullPath}: translating studiomdl's empty bounds sentinel to a native point bound for a geometry-free model." );
			return new BBox( Vector3.Zero, Vector3.Zero );
		}
		ValidateBounds( mdl.HullMin, mdl.HullMax );
		return new BBox( mdl.HullMin, mdl.HullMax );
	}

	private static void ValidateBounds( Vector3 mins, Vector3 maxs )
	{
		if ( !IsFinite( mins ) || !IsFinite( maxs )
			|| mins.x > maxs.x || mins.y > maxs.y || mins.z > maxs.z )
			throw new InvalidDataException( "Model bounds are non-finite or inverted." );
	}

	private static bool IsFinite( Vector3 value ) => float.IsFinite( value.x ) && float.IsFinite( value.y ) && float.IsFinite( value.z );
}
