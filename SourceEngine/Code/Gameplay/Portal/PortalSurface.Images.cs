namespace Source1.Portals;

public sealed partial class PortalSurface
{
	// The owner simulates the crossing. Other clients only need an image
	// of the replicated pose on the far side, including animated bones.
	sealed class PortalImage
	{
		public PlayerController Player;
		public PlayerController Viewer => Player is { IsProxy: false } ? Player : null;
		public Rigidbody Body;
		public List<GameObject> Parts;
		public System.IDisposable BoneHook;
		public bool Observed;
		public Dictionary<ModelPhysics, RemoteRagdoll> Ragdolls;
		public readonly List<PortalVisual> Visuals = [];
	}

	// Each rigid part has its own endpoint. A loose joint can change its
	// relative angle during the tick in which the assembly passes through.
	sealed class PortalVisual( ModelRenderer source, ModelRenderer ghost )
	{
		public readonly ModelRenderer Source = source;
		public readonly ModelRenderer Ghost = ghost;
		public CrossingMotion Motion;

		public void UpdateAppearance()
		{
			Ghost.Tint = Source.Tint;
			Ghost.BodyGroups = Source.BodyGroups;
			Ghost.MaterialOverride = Source.MaterialOverride;
			Ghost.MaterialGroup = Source.MaterialGroup;

			// Slot overrides can change independently of the material group.
			// Setting an unchanged slot still invalidates the renderer's draws.
			var slots = Source.Materials;
			var copies = Ghost.Materials;
			int count = slots.Count;
			for ( int i = 0; i < count; ++i )
			{
				var material = slots.GetOverride( i );
				if ( material != copies.GetOverride( i ) ) copies.SetOverride( i, material );
			}
		}

		// The renderer bounds can already be at the physics endpoint while part
		// of the model is still visible through the cut.
		public BBox Bounds( Transform inverse )
		{
			var bounds = Source.Bounds.Transform( inverse );
			if ( Motion is null || !Source.Model.IsValid() ) return bounds;
			var rendered = Motion.Apply( Source.WorldTransform );
			return bounds.AddBBox( Source.Model.Bounds.Transform( inverse.ToWorld( rendered ) ) );
		}

		public void Deconstruct( out ModelRenderer original, out ModelRenderer copy ) => (original, copy) = (Source, Ghost);
	}

	// Only interpolate the render pose. Gameplay must always see the
	// validated exit position, including between fixed steps.
	sealed class CrossingMotion( Transform start, Transform end )
	{
		readonly double _time = Time.NowDouble;
		readonly float _duration = Time.Delta;
		float Fraction => _duration > 0 ? (float)((Time.NowDouble - _time) / _duration) : 1;
		ulong _frame = ulong.MaxValue;
		Transform _pose;

		public Transform Apply( Transform world )
		{
			if ( _frame != Application.FrameCount )
			{
				_frame = Application.FrameCount;
				_pose = global::Transform.Lerp( start, end, Fraction, true );
			}
			return _pose.ToWorld( end.ToLocal( world ) );
		}

		public void Update( PortalVisual visual, bool finish = false )
		{
			if ( finish || Fraction >= 1 ) visual.Motion = null;
			var source = visual.Source;
			if ( !source.IsValid() || !source.SceneObject.IsValid() ) return;
			if ( visual.Motion is not null && source is SkinnedModelRenderer ) return;
			source.SceneObject.Transform = visual.Motion is null ? source.WorldTransform : Apply( source.WorldTransform );
		}
	}

	void InterpolateGroup( PortalImage image, TravelGroup group )
	{
		foreach ( var visual in image.Visuals )
		{
			var body = visual.Source.GetComponentInParent<Rigidbody>();
			if ( body.IsValid() && group.StepPoses.TryGetValue( body, out var pose ) )
				visual.Motion = new( Through( pose ), body.WorldTransform );
		}

		// ModelPhysics drives its bones from individual bodies. Override their
		// model-space poses before animation derives the remaining bones.
		List<(ModelPhysics Model, int Bone, Transform Start, Transform End)> bones = null;
		foreach ( var root in group.Roots )
		{
			if ( root.GetComponent<ModelPhysics>() is not { } model ) continue;
			foreach ( var part in model.Bodies )
			{
				if ( !group.StepPoses.TryGetValue( part.Component, out var pose ) ) continue;
				bones ??= [];
				bones.Add( (model, part.Bone, Through( pose ), part.Component.WorldTransform) );
			}
		}
		if ( bones is null ) return;

		var time = Time.NowDouble;
		var duration = Time.Delta;
		image.BoneHook = Scene.AddHook( GameObjectSystem.Stage.UpdateBones, -1, () =>
		{
			var t = duration > 0 ? (float)((Time.NowDouble - time) / duration) : 1;
			if ( t >= 1 ) return;

			foreach ( var (model, bone, start, end) in bones )
			{
				if ( !model.IsValid() || !model.Renderer.IsValid() || !model.Renderer.SceneModel.IsValid() ) continue;
				var pose = global::Transform.Lerp( start, end, t, true );
				model.Renderer.SceneModel.SetBoneOverride( bone, model.WorldTransform.ToLocal( pose ) );
			}
		}, nameof( PortalSurface ), "Interpolate ragdoll through opening" );
	}

	readonly Dictionary<GameObject, PortalImage> _images = [];
	readonly HashSet<ModelRenderer> _sources = [];
	System.Action<ModelRenderer> _collectRenderer;

	// Attachments can be equipped or removed while the actor stays in the
	// opening. Walk only its active subtree without allocating a result array.
	void Collect( GameObject root )
	{
		if ( !root.IsValid() || !root.Active || root.Tags.Has( "firstperson" ) || root.Tags.Has( "viewmodel" ) ) return;
		root.Components.ForEach<ModelRenderer>( nameof( PortalSurface ), false, _collectRenderer ??= CollectRenderer );
		foreach ( var child in root.Children ) Collect( child );
	}

	void CollectRenderer( ModelRenderer source )
	{
		if ( source.Model.IsValid() && !source.RenderOptions.Overlay ) _sources.Add( source );
	}

	void Observe( GameObject root, Rigidbody body, PlayerController player, TravelGroup group )
	{
		if ( Application.IsHeadless ) return;
		var bounds = Bounds( body, player, group );
		var aperture = Aperture;
		var center = aperture.PointToLocal( group?.MassCenter ?? bounds.Center );
		if ( center.x < -SurfaceOffset || (player.IsValid() && !InsideOpening( center )) ) return;
		var local = bounds.Transform( aperture.ToLocal( global::Transform.Zero ) );
		if ( local.Mins.x > Size.HalfWidth * 0.5f || !local.Overlaps( TouchBox ) ) return;

		if ( !_images.ContainsKey( root ) && !Linked._owned.ContainsKey( root ) && Linked._images.Remove( root, out var image ) )
			_images.Add( root, image );
		var observed = TrackImage( root, body, player, group );
		observed.Observed = true;
		if ( group is null ) return;
		foreach ( var part in group.Roots )
		{
			if ( part.GetComponent<ModelPhysics>() is not { IsProxy: true } model ) continue;
			observed.Ragdolls ??= [];
			if ( !observed.Ragdolls.ContainsKey( model ) )
				observed.Ragdolls.Add( model, new RemoteRagdoll( this, model ) );
		}
	}

	void PruneImages()
	{
		if ( _images.Count == 0 ) return;
		_stale.Clear();
		foreach ( var (root, image) in _images )
		{
			if ( !image.Observed && !_owned.ContainsKey( root ) &&
				(!root.IsValid() || !root.IsProxy || (!AtOpening( image ) && !Linked.AtOpening( image ))) )
				_stale.Add( root );
			image.Observed = false;
			// The previous crossing step is over. Unregister here because
			// removing a callback during UpdateBones skips the next listener.
			image.BoneHook?.Dispose();
			image.BoneHook = null;
		}
		foreach ( var root in _stale ) ReleaseImage( root );
	}

	bool AtOpening( PortalImage image )
	{
		var inverse = Aperture.ToLocal( global::Transform.Zero );
		foreach ( var (source, _) in image.Visuals )
		{
			if ( !source.IsValid() || !source.Active ) continue;
			var bounds = source.Bounds.Transform( inverse );
			if ( bounds.Mins.x <= 0 && bounds.Overlaps( TouchBox ) ) return true;
		}
		return false;
	}

	// After a network teleport the visible pose can change rooms before
	// the next physics step. Use the existing image on the new side now.
	void ReceiveImages()
	{
		if ( Linked._images.Count == 0 ) return;
		_stale.Clear();
		foreach ( var (root, image) in Linked._images )
		{
			if ( !root.IsValid() || !root.IsProxy || Linked._owned.ContainsKey( root ) ) continue;
			if ( !Linked.AtOpening( image ) && AtOpening( image ) ) _stale.Add( root );
		}
		foreach ( var root in _stale )
		{
			_images.Add( root, Linked._images[root] );
			Linked._images.Remove( root );
		}
	}

	void ReleaseImage( GameObject root, PortalSurface destination = null, bool closing = false )
	{
		if ( !_images.Remove( root, out var image ) ) return;
		image.BoneHook?.Dispose();
		image.BoneHook = null;
		foreach ( var visual in image.Visuals ) visual.Motion?.Update( visual, finish: true );

		// The two halves exchange rooms at the crossing. Keep the model and
		// skeleton alive and let the exit refresh the set of attached renderers.
		if ( destination.IsValid() && image.Ragdolls is null )
		{
			destination.ReleaseImage( root );
			destination._images.Add( root, image );
			return;
		}

		if ( image.Ragdolls is not null )
			foreach ( var ragdoll in image.Ragdolls.Values ) ragdoll.Release( closing ? this : null );
		foreach ( var (_, ghost) in image.Visuals )
			if ( ghost.IsValid() ) ghost.GameObject.Destroy();
	}

	PortalImage TrackImage( GameObject actor, Rigidbody body, PlayerController player, TravelGroup assembly )
	{
		if ( !_images.TryGetValue( actor, out var image ) )
		{
			image = new PortalImage();
			_images.Add( actor, image );
		}

		image.Body = body;
		image.Player = player;
		// The search for the next remote assembly reuses the same group.
		if ( assembly is null ) image.Parts = null;
		else
		{
			image.Parts ??= [];
			image.Parts.Clear();
			foreach ( var root in assembly.Roots ) image.Parts.Add( root );
		}
		return image;
	}

	// Equipment and models can change after physics, even on frames without
	// a simulation step. Collect the world renderers just before drawing.
	void UpdateGhosts( GameObject actor, PortalImage image )
	{
		if ( image.Parts is null ) Collect( actor );
		else
			foreach ( var root in image.Parts ) Collect( root );

		// Networked models and attachments can arrive after their physics.
		// Keep unchanged renderers and only build copies for new parts.
		for ( int i = image.Visuals.Count - 1; i >= 0; --i )
		{
			var (source, ghost) = image.Visuals[i];
			if ( ghost.IsValid() )
			{
				if ( _sources.Remove( source ) && Belongs( source ) )
				{
					if ( ghost.Model != source.Model ) ghost.Model = source.Model;
					continue;
				}
				ghost.RenderOptions.Game = false;
				ghost.GameObject.Destroy();
			}
			image.Visuals[i].Motion?.Update( image.Visuals[i], finish: true );
			image.Visuals.RemoveAt( i );
		}

		foreach ( var source in _sources )
		{
			if ( !Belongs( source ) ) continue;
			var go = new GameObject( false, $"{source.GameObject.Name} (through portal)" );
			go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			go.NetworkMode = NetworkMode.Never;
			var ghost = source is SkinnedModelRenderer ? go.AddComponent<SkinnedModelRenderer>() : go.AddComponent<ModelRenderer>();
			ghost.CopyFrom( source );
			if ( image.Viewer.IsValid() ) go.Tags.Add( ViewerCloneTag );
			if ( ghost is SkinnedModelRenderer animated ) animated.UseAnimGraph = false;
			ghost.RenderOptions.Game = false;
			ghost.RenderType = ModelRenderer.ShadowRenderType.Off;
			go.WorldTransform = Through( source.WorldTransform );
			go.Enabled = true;
			image.Visuals.Add( new( source, ghost ) );
		}
		_sources.Clear();

		bool Belongs( ModelRenderer source ) => image.Player.IsValid() ||
			(!source.Tags.Has( "viewer" ) && (image.Parts is not null || source.GetComponentInParent<Rigidbody>() == image.Body));
	}

	void UpdateClones()
	{
		if ( !IsLinked ) return;
		ReceiveImages();
		if ( _images.Count == 0 ) return;
		var inverse = Aperture.ToLocal( global::Transform.Zero );
		var camera = Scene.Camera;
		foreach ( var (actor, image) in _images )
		{
			UpdateGhosts( actor, image );
			var player = image.Viewer;
			var inside = player.IsValid() && camera.IsValid()
				&& (RedirectingEye || InsideViewer( player, Linked.ThroughPoint( camera.View.Position ), camera.View.ZNear ));
			foreach ( var visual in image.Visuals )
			{
				var (source, ghost) = visual;
				visual.Motion?.Update( visual );
				if ( !ghost.IsValid() ) continue;
				// A shadows-only renderer still has the game layer enabled.
				ghost.RenderOptions.Game = !inside && source.RenderOptions.Game
					&& source.RenderType != ModelRenderer.ShadowRenderType.ShadowsOnly && visual.Bounds( inverse ).Overlaps( HoleBox );
				if ( !ghost.RenderOptions.Game ) continue;

				// Use the renderer's interpolated pose for both halves of the cut.
				var root = source.SceneObject.IsValid() ? source.SceneObject.Transform : source.WorldTransform;
				if ( visual.Motion is not null && source is SkinnedModelRenderer )
					root = visual.Motion.Apply( source.WorldTransform );
				ghost.WorldTransform = Through( root );
				visual.UpdateAppearance();
			}
		}
	}

	// A renderer moved during pre-render rebuilds its skeleton in FinishUpdate.
	// Copy the final pose afterwards so the two halves always use the same frame.
	void ISceneStage.End()
	{
		if ( !IsLinked || _images.Count == 0 || Application.IsHeadless ) return;
		var through = Through( global::Transform.Zero );
		foreach ( var image in _images.Values )
		foreach ( var visual in image.Visuals )
		{
			var (source, ghost) = visual;
			if ( source is not SkinnedModelRenderer skinned || !skinned.IsValid() || !skinned.SceneModel.IsValid() ) continue;
			var copy = ghost as SkinnedModelRenderer;
			var visible = copy.IsValid() && copy.RenderOptions.Game && skinned.Model == copy.Model && copy.SceneModel.IsValid();
			var motion = visual.Motion;
			if ( !visible && motion is null ) continue;

			// Facial controls deform the mesh independently of its bones.
			if ( visible && skinned.Model.MorphCount > 0 )
			{
				var weights = skinned.SceneModel.Morphs;
				var mirrored = copy.SceneModel.Morphs;
				int count = weights.Count;
				for ( int i = 0; i < count; ++i )
				{
					var weight = weights.Get( i );
					if ( mirrored.Get( i ) != weight ) mirrored.Set( i, weight, 0 );
				}
			}

			// Animated props keep render bones in world space. Apply the same
			// interpolated movement to both halves after animation has finished.
			var pose = skinned.BoneWorldTransforms;
			if ( motion is not null ) skinned.SceneModel.Transform = motion.Apply( skinned.WorldTransform );
			for ( int i = 0; i < pose.Length; ++i )
			{
				var bone = motion is null ? pose[i] : motion.Apply( pose[i] );
				if ( motion is not null ) skinned.SceneModel.SetBoneWorldTransform( i, bone );
				if ( visible ) copy.SceneModel.SetBoneWorldTransform( i, through.ToWorld( bone ) );
			}
		}
	}
}
