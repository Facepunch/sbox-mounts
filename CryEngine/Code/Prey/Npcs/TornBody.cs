using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Prey;

/// <summary>
/// A body that doesn't hold together, on this machine: it's in several places at once for a few frames, smeared and darker each time,
/// and now and then not where it is at all.
/// </summary>
internal sealed class TornBody( GameObject holder, Func<GameObject> body )
{
	const int Copies = 3, Smears = 5;

	readonly List<(SkinnedModelRenderer From, SkinnedModelRenderer[] To)> copies = new();
	readonly List<SpriteRenderer> smears = new();
	readonly HashSet<ModelRenderer> hidden = new();
	bool hides;

	/// <summary>It's somewhere else, and less and less like itself.</summary>
	/// <param name="gone">How far that has got, from 0 to 1.</param>
	/// <param name="size">How large it has become, next to how large it is.</param>
	/// <param name="large">How far it's strewn, next to a person.</param>
	public void Jump( Vector3 middle, float gone, float size, float large = 1 )
	{
		if ( body() is not { } whole || !whole.IsValid() )
			return;
		if ( copies.Count == 0 )
		{
			foreach ( var worn in whole.GetComponentsInChildren<SkinnedModelRenderer>().Where( x => x.Model is not null && x.Active ) )
				copies.Add( (worn, Enumerable.Range( 0, Copies ).Select( _ => Copy( worn ) ).ToArray()) );
		}
		var random = Game.Random;
		hides = random.Float() < gone * 0.85f;
		var tint = Color.Lerp( Color.White, new Color( 0.02f, 0.02f, 0.03f ), MathF.Min( gone * 1.3f, 1 ) );
		for ( int i = 0; i < Copies; i++ )
		{
			bool shown = random.Float() < 0.25f + 0.65f * gone || hides && i == 0;
			float far = MathX.Lerp( 5, 26, gone ) * large;
			var aside = i == 0 && hides ? Vector3.Random * 3 : new Vector3( random.Float( -far, far ), random.Float( -far, far ), random.Float( -far, far ) * 0.3f );
			var turn = Rotation.FromYaw( random.Float( -50, 50 ) * gone );
			var stretch = new Vector3( random.Float( 0.8f, 1.25f ), random.Float( 0.8f, 1.25f ), random.Float( 0.75f, 1.2f ) );
			stretch = Vector3.Lerp( Vector3.One, stretch, gone ) * size;
			foreach ( var (from, to) in copies )
			{
				if ( !to[i].IsValid() )
					continue;
				to[i].Enabled = shown && from.IsValid();
				if ( !to[i].Enabled )
					continue;
				to[i].Tint = from.Tint * tint;
				to[i].WorldTransform = global::Transform.Zero;
				var pose = from.GetBoneTransforms( true );
				var all = from.Model.Bones.AllBones;
				for ( int b = 0; b < pose.Length && b < all.Count; b++ )
					to[i].SetBoneTransform( all[b], new Transform( middle + aside + turn * ((pose[b].Position - middle) * stretch), turn * pose[b].Rotation, pose[b].Scale * size ) );
			}
		}
		for ( int i = 0; i < Smears; i++ )
			Smear( i, random.Float() < 0.2f + 0.7f * gone, middle, size * large );
	}

	/// <summary>Of where it last was, one after another goes. None can come back, as it would have forgotten how it stood.</summary>
	public void Flicker( float left )
	{
		for ( int i = 0; i < Copies; i++ )
		{
			if ( Game.Random.Float() < left * 0.8f )
				continue;
			foreach ( var copy in copies.Select( x => x.To[i] ).Where( x => x.IsValid() ) )
				copy.Enabled = false;
		}
		foreach ( var smear in smears.Where( x => x.IsValid() ) )
			smear.Enabled = Game.Random.Float() < left * 0.8f;
	}

	SkinnedModelRenderer Copy( SkinnedModelRenderer from )
	{
		var go = new GameObject( holder, true, "copy" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Absolute;
		go.WorldTransform = global::Transform.Zero;
		var made = go.AddComponent<SkinnedModelRenderer>();
		made.Model = from.Model;
		made.UseAnimGraph = false;
		made.MaterialOverride = from.MaterialOverride;
		made.BodyGroups = from.BodyGroups;
		made.RenderType = ModelRenderer.ShadowRenderType.Off;
		made.Enabled = false;
		return made;
	}

	void Smear( int which, bool shown, Vector3 middle, float size )
	{
		if ( which >= smears.Count )
		{
			var go = new GameObject( holder, true, "smear" );
			go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			var made = go.AddComponent<SpriteRenderer>();
			made.Lighting = made.Shadows = false;
			made.DepthFeather = 6;
			smears.Add( made );
		}
		var smear = smears[which];
		var pictures = TyphonPictures.Of( which % 2 == 0 ? TyphonPictures.Smear : TyphonPictures.Tear );
		if ( !smear.IsValid() )
			return;
		smear.Enabled = shown && pictures.Length > 0;
		if ( !smear.Enabled )
			return;
		var random = Game.Random;
		smear.Sprite = Sprite.FromTexture( random.FromArray( pictures ) );
		smear.Size = new Vector2( random.Float( 26, 60 ), random.Float( 22, 52 ) ) * MathF.Max( size, 0.7f );
		smear.Color = new Color( 0.012f, 0.012f, 0.018f, random.Float( 0.4f, 1 ) );
		smear.FlipHorizontal = random.Float() < 0.5f;
		smear.WorldPosition = middle + new Vector3( random.Float( -16, 16 ), random.Float( -16, 16 ), random.Float( -30, 32 ) ) * size;
	}

	/// <summary>The body itself stays on, and just isn't drawn while it's elsewhere. For just before a frame is.</summary>
	public void Hide()
	{
		if ( body() is not { } whole || !whole.IsValid() )
			return;
		foreach ( var renderer in whole.GetComponentsInChildren<ModelRenderer>() )
		{
			if ( renderer.SceneObject is not { } looks || !looks.IsValid() )
				continue;
			if ( hides && looks.RenderingEnabled )
			{
				looks.RenderingEnabled = false;
				hidden.Add( renderer );
			}
			else if ( !hides && hidden.Remove( renderer ) )
				looks.RenderingEnabled = true;
		}
	}

	/// <summary>It's whole again, and nothing else of it is left.</summary>
	public void Clear()
	{
		hides = false;
		foreach ( var renderer in hidden )
		{
			if ( renderer.IsValid() && renderer.SceneObject is { } looks && looks.IsValid() )
				looks.RenderingEnabled = true;
		}
		hidden.Clear();
		foreach ( var copy in copies.SelectMany( x => x.To ).Where( x => x.IsValid() ) )
			copy.DestroyGameObject();
		foreach ( var smear in smears.Where( x => x.IsValid() ) )
			smear.DestroyGameObject();
		copies.Clear();
		smears.Clear();
	}
}
