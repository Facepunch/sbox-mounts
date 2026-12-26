using System;
using System.IO;
using Sandbox.Mounting;

namespace Source1.Vtmb;

internal sealed class ModelLoader( string fullPath ) : ResourceLoader<Mount>, IPreparedModelLoader
{
	private volatile Task<(SourceModel Source, ModelBuilder Clips)> _preparing;
	private volatile WeakReference<Model> _built;

	protected override object Load()
	{
		var pending = _preparing;
		var model = pending is null ? Host.ReadVtmbModel( fullPath ).Build( Path ) : BuildPrepared();
		if ( model.IsValid() && !model.IsError )
			_built = new( model );
		return model;

		Model BuildPrepared()
		{
			var (source, clips) = pending.GetAwaiter().GetResult();
			return source.Build( Path, clips );
		}
	}

	public async Task<Model> LoadPreparedAsync()
	{
		await GameTask.MainThread();
		var mount = Host;
		if ( !mount.IsMounted || !ReferenceEquals( mount.GetByPath( Path ), this ) )
			return null;
		if ( _built?.TryGetTarget( out var cached ) == true && cached.IsValid() && !cached.IsError )
			return cached;

		var pending = _preparing ??= GameTask.RunInThreadAsync( () =>
		{
			var source = mount.ReadVtmbModel( fullPath );
			return (source, source.BuildAnimations());
		} );
		try
		{
			await pending;
			if ( mount.IsMounted && ReferenceEquals( mount.GetByPath( Path ), this ) )
				return await Model.LoadAsync( Path );
			return null;
		}
		finally
		{
			if ( ReferenceEquals( _preparing, pending ) )
				_preparing = null;
		}
	}

	// The animation skeleton and clips are resources below the model, made when something first loads them.
	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = default;
		if ( name.Equals( ModelAnimationResources.SkeletonName, System.StringComparison.OrdinalIgnoreCase ) )
		{
			type = ResourceType.AnimationSkeleton;
			return new ModelSkeletonLoader( fullPath );
		}

		if ( !name.EndsWith( ".anim", System.StringComparison.OrdinalIgnoreCase ) )
			return null;

		type = ResourceType.AnimationClip;
		return new ModelClipLoader( fullPath, name[..^5] );
	}
}

internal sealed partial class SourceModelBuilder( Mount mount, string fullPath )
{
	private Mount Host { get; } = mount;
	private string FullPath { get; } = fullPath;
	private string ContentRoot { get; } = SourceGameMount.GetContentRoot( fullPath, "models" );
	internal Model BuildModel( MdlFile mdl, VtxFile vtx, PhyFile physics, IReadOnlyList<MdlFile> animationBanks, string name = null, ModelBuilder animated = null )
	{
		var timer = System.Diagnostics.Stopwatch.StartNew();
		var builder = (animated ?? Model.Builder).WithName( name );
		var viewBounds = GetViewBounds( mdl );
		var flexNames = mdl.FlexNames.ToArray();
		var bodyGroupNames = AddBodyGroups( builder, mdl );
		var materials = new MaterialSlots( this, mdl, vtx );
		var boneTransforms = GetBoneTransforms( mdl );
		var boneBounds = AddGeometry( builder, mdl, vtx, materials, viewBounds, bodyGroupNames, flexNames );
		materials.AddGroups( builder );

		var boneNames = AddSkeleton( builder, mdl, boneBounds, boneTransforms, parentLocal: vtx == null );
		PhysicsPlan physicsPlan = null;
		if ( physics != null )
		{
			try
			{
				physicsPlan = PreparePhysics( physics, mdl, boneTransforms, boneNames );
			}
			catch ( InvalidDataException e )
			{
				Log.Trace( $"{FullPath}: physics was not imported: {e.Message}" );
			}
			if ( physicsPlan != null )
				AddPhysics( builder, physics, physicsPlan );
		}

		AddMetadata( builder, mdl, boneNames );
		AddHitboxes( builder, mdl, boneNames );
		AddGameData( builder, mdl, physics );
		builder.WithData( SourceAnimations.StoredSequences( mdl, animationBanks ) );
		if ( boneNames.Length > 0 && name is not null )
		{
			var resources = Host.RememberAnimations( FullPath, mdl, animationBanks );
			builder.WithData( new SourceModelAnimationData
			{
				Skeleton = $"{name}/{ModelAnimationResources.SkeletonName}",
				ClipFolder = name,
				Clips = resources.ClipNames.ToArray()
			} );
		}
		var geometryMs = timer.Elapsed.TotalMilliseconds;
		if ( animated is null )
			AddAnimations( builder, mdl, animationBanks );
		var animationMs = timer.Elapsed.TotalMilliseconds - geometryMs;

		builder.WithViewBounds( viewBounds );
		var result = builder.Create();
		if ( timer.Elapsed.TotalMilliseconds > 100 )
			Log.Info( $"[load] build {FullPath}: geometry {geometryMs:0}ms, animations {animationMs:0}ms, create {timer.Elapsed.TotalMilliseconds - geometryMs - animationMs:0}ms" );
		if ( physicsPlan != null )
			ValidatePhysics( result, physics, physicsPlan );
		return result;
	}
}
