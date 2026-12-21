using Sandbox;
using Sandbox.Animation;
using Sandbox.Mounting;
using SourceEngine2.Formats;
using System;
using System.Collections.Generic;
using KV = System.Collections.Generic.Dictionary<string, object>;

namespace SourceEngine2.Base;

sealed class AnimationLoader( Content content, string file ) : ResourceLoader
{
	protected override object Load()
	{
		if ( content.Read( file ) is not { } bytes ) return null;
		var data = CompiledResource.Read( bytes ).ReadData();
		return Type == ResourceType.AnimationSkeleton ? LoadSkeleton( data ) : LoadClip( Path, data );
	}

	Skeleton LoadSkeleton( KV data )
	{
		var refs = data.Items( "m_secondarySkeletons" );
		var rigs = refs.Length == 0 ? Array.Empty<Skeleton>() : new Skeleton[refs.Length];
		for ( int i = 0; i < refs.Length; ++i )
		{
			if ( refs[i] is not KV item || ResolveSkeleton( item ) is not { IsError: false } rig ) return null;
			rigs[i] = rig;
		}
		return CompiledAnimation.CreateSkeleton( Path, data, rigs );
	}

	Clip LoadClip( string path, KV data )
	{
		if ( ResolveSkeleton( data ) is not { IsError: false } skeleton ) return null;
		var refs = data.Items( "m_secondaryAnimations" );
		var clips = refs.Length == 0 ? Array.Empty<Clip>() : new Clip[refs.Length];
		for ( int i = 0; i < refs.Length; i++ )
		{
			var clip = refs[i] is KV item && item.ContainsKey( "m_nNumFrames" )
				? LoadClip( $"{path}/secondary_{i}.anim", item )
				: ResolveClip( refs[i] );
			if ( clip is not { IsError: false } ) return null;
			clips[i] = clip;
		}
		ClipEvent.Import( data );
		return CompiledAnimation.CreateClip( path, data, skeleton, clips );
	}

	Clip ResolveClip( object reference ) =>
		content.FindDependency( System.IO.Path.ChangeExtension( ReferencePath( reference ), ".anim" ), ResourceType.AnimationClip ) is { } uri ? Clip.Load( uri ) : null;

	Skeleton ResolveSkeleton( KV data ) =>
		content.FindDependency( System.IO.Path.ChangeExtension( ReferencePath( data.GetValueOrDefault( "m_skeleton" ) ), ".skel" ), ResourceType.AnimationSkeleton ) is { } uri ? Skeleton.Load( uri ) : null;

	static string ReferencePath( object value )
	{
		if ( value is not KV reference ) return value as string;
		if ( reference.GetValueOrDefault( "Path" ) is string { Length: > 0 } path ) return path;
		return Guid.TryParse( reference.GetValueOrDefault( "Id" ) as string, out var id ) ? ((ResourceId)id).ResolvePath() : null;
	}
}
