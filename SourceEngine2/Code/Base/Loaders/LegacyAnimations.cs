using Sandbox;
using Sandbox.Animation;
using Sandbox.Mounting;
using SourceEngine2.Formats;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KV = System.Collections.Generic.Dictionary<string, object>;

namespace SourceEngine2.Base;

// Legacy clips use the owning model's skeleton and the element-to-bone table in its animation group.
sealed class LegacyAnimations
{
	readonly Content content;
	readonly KV skeleton;
	readonly HashSet<string> morphs = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, ClipSource> clips = new( StringComparer.OrdinalIgnoreCase );
	public bool HasSkeleton => skeleton?.Items( "m_boneName" ).Length > 0;

	public LegacyAnimations( string path, Content content )
	{
		this.content = content;
		if ( content.ReadDependency( path ) is not { } bytes ) return;
		var root = CompiledResource.Read( bytes );
		var model = root.ReadData();
		skeleton = model.GetValueOrDefault( "m_modelSkeleton" ) as KV;
		if ( !HasSkeleton ) return;

		var visited = new HashSet<string>( StringComparer.OrdinalIgnoreCase ) { path };
		AddModel( root, model );

		void AddModel( CompiledResource file, KV data )
		{
			AddGroup( file.ReadData( "AGRP" ), file );
			foreach ( var group in data.Items( "m_refAnimGroups" ).OfType<string>() )
			{
				if ( !visited.Add( group ) || content.ReadDependency( group ) is not { } external ) continue;
				var resource = CompiledResource.Read( external );
				AddGroup( resource.ReadData(), resource );
			}

			foreach ( var include in data.Items( "m_refAnimIncludeModels" ).OfType<string>() )
			{
				if ( !visited.Add( include ) || content.ReadDependency( include ) is not { } child ) continue;
				var resource = CompiledResource.Read( child );
				AddModel( resource, resource.ReadData() );
			}
		}

		void AddGroup( KV group, CompiledResource file )
		{
			if ( group?.GetValueOrDefault( "m_decodeKey" ) is not KV key ) return;
			foreach ( var channel in key.Items( "m_dataChannelArray" ).Cast<KV>() )
				if ( channel.GetValueOrDefault( "m_szVariableName" ) is "data" )
					morphs.UnionWith( channel.Items( "m_szElementNameArray" ).OfType<string>() );

			void AddAnimations( KV data )
			{
				foreach ( var anim in data.Items( "m_animArray" ).Cast<KV>() )
					clips.TryAdd( (string)anim["m_name"], new ClipSource( key, data, anim ) );
			}

			if ( file.ReadData( "ANIM" ) is { } embedded )
			{
				AddAnimations( embedded );
				var sequences = file.ReadData( "ASEQ" );
				var names = sequences.Items( "m_localSequenceNameArray" );
				foreach ( var sequence in sequences.Items( "m_localS1SeqDescArray" ).Cast<KV>() )
				{
					var refs = (sequence.GetValueOrDefault( "m_fetch" ) as KV).Items( "m_localReferenceArray" );
					if ( refs.Length != 1 ) continue;
					var index = Convert.ToInt32( refs[0] );
					if ( (uint)index < names.Length && Find( (string)names[index] ) is { } create )
						clips.TryAdd( (string)sequence["m_sName"], create );
				}
			}

			// Older groups pack every named clip into one VANIM. Split groups can load each file on demand.
			var files = group.Items( "m_localHAnimArray" );
			if ( files is [string packed] && packed.Length > 0 && content.ReadDependency( packed ) is { } bytes )
			{
				var data = CompiledResource.Read( bytes ).ReadData();
				AddAnimations( data );
				if ( data.Items( "m_animArray" ).FirstOrDefault() is KV first )
					clips.TryAdd( Path.GetFileNameWithoutExtension( packed ), Find( (string)first["m_name"] ) );
				return;
			}

			foreach ( var external in files.OfType<string>().Where( x => x.Length > 0 ) )
				clips.TryAdd( Path.GetFileNameWithoutExtension( external ), new ClipSource( key, External: external ) );
		}
	}

	sealed record ClipSource( KV Key, KV Data = null, KV Animation = null, string External = null );

	ClipSource Find( string name ) => clips.GetValueOrDefault( name );
	public bool HasClip( string name ) => clips.ContainsKey( name );

	public Clip CreateClip( string name, Skeleton rig, string path )
	{
		if ( Find( name ) is not { } clip ) return null;
		if ( clip.External is null ) return LegacyClip.Create( rig, path, clip.Key, clip.Data, clip.Animation );
		if ( content.ReadDependency( clip.External ) is not { } bytes ) return null;
		var data = CompiledResource.Read( bytes ).ReadData();
		return data.Items( "m_animArray" ).FirstOrDefault() is KV anim ? LegacyClip.Create( rig, path, clip.Key, data, anim ) : null;
	}

	public Skeleton CreateSkeleton( string path )
	{
		var builder = Skeleton.Builder;
		var names = skeleton.Items( "m_boneName" );
		var parents = skeleton.Items( "m_nParent" );
		var flags = skeleton.Items( "m_nFlag" );
		var parentBones = parents.Select( Convert.ToInt32 ).ToHashSet();
		var positions = skeleton.Items( "m_bonePosParent" );
		var rotations = skeleton.Items( "m_boneRotParent" );
		var scales = skeleton.Items( "m_boneScaleParent" );
		for ( int i = 0; i < names.Length; ++i )
		{
			int parent = Convert.ToInt32( parents[i] );
			// Generated cloth leaves store model-space positions. The model's cloth drivers
			// pose them. Publishing their positions as local animation tracks stretches the mesh.
			const int proceduralCloth = 0x400000 | 0x8;
			if ( parent < 0 && !parentBones.Contains( i ) && i < flags.Length
				&& (Convert.ToInt32( flags[i] ) & proceduralCloth) == proceduralCloth ) continue;
			var p = (object[])positions[i];
			var r = (object[])rotations[i];
			var transform = new Transform( new Vector3( Convert.ToSingle( p[0] ), Convert.ToSingle( p[1] ), Convert.ToSingle( p[2] ) ),
				new Rotation( Convert.ToSingle( r[0] ), Convert.ToSingle( r[1] ), Convert.ToSingle( r[2] ), Convert.ToSingle( r[3] ) ),
				i < scales.Length ? Convert.ToSingle( scales[i] ) : 1 );
			builder.AddBone( (string)names[i], transform, parent < 0 ? null : (string)names[parent] );
		}
		var channels = morphs.Except( names.OfType<string>(), StringComparer.OrdinalIgnoreCase ).Where( x => !string.IsNullOrWhiteSpace( x ) ).ToArray();
		if ( channels.Length > 0 ) builder.AddMorphChannels( channels );
		return builder.Create( path );
	}
}
