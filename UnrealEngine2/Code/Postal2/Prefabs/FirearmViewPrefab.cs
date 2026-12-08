using Sandbox;
using System.Collections.Generic;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class FirearmViewPrefab( FirearmData data, string graph, string actionSound = null, string modelPath = null ) : Base.WeaponViewPrefab( modelPath ?? data.ViewModel, graph, data.Skins )
{
	internal FirearmViewPrefab WithSilencer( string weaponGraph )
	{
		var view = new FirearmViewPrefab( data, weaponGraph, actionSound, data.CatModel ?? data.ViewModel ) { NotifyEffects = NotifyEffects };
		foreach ( var cue in NotifySounds ) view.NotifySounds.Add( cue.Key, cue.Value );
		return view;
	}

	protected override BaseWeaponModel AddWeaponModel( SkinnedModelRenderer model )
	{
		var root = model.GameObject;
		if ( data.BeanBag is not null ) model.CreateBoneObjects = true;
		var view = data.BeanBag is null ? root.AddComponent<FirearmView>() : root.AddComponent<BeanBagView>();
		view.TracerEffect = data.UseBulletTracer ? GameObject.GetPrefab( $"mount://{Host.Ident}/{BulletTracerPrefab.AssetPath}" ) : null;
		view.ActionNotify = data.ActionNotify;
		if ( actionSound is not null ) view.ActionSound = GameResource.Load<SoundEvent>( $"mount://{Host.Ident}/{actionSound}" );
		view.Bone = data.MuzzleBone;
		view.Offset = data.MuzzleOffset.WithY( -data.MuzzleOffset.y ) * Units.InchesPerUnit;
		if ( modelPath is not null )
		{
			if ( data.AttachCat )
				view.Cat = data.Silencer.Create( Socket( data.CatBone ), data.CatPlacement, Host.Ident, firstPerson: true );
			if ( !data.KeepMuzzleFlash && data.CatFlash is not null )
			{
				view.MuzzleGameObject = new GameObject( Socket( view.Bone ), true, "Muzzle" ) { LocalTransform = new Transform( view.Offset, data.MuzzleRotation ) };
				view.MuzzleEffect = GameObject.GetPrefab( $"mount://{Host.Ident}/{data.CatFlash}" );
			}
			if ( !data.KeepMuzzleFlash ) return view;
		}
		var emitters = new List<ParticleEmitter>();
		view.PrimaryFlash = BuildFlash( data.Flashes[0] );
		view.AlternateFlash = BuildFlash( data.Flashes[1] );
		foreach ( var layer in data.AdditionalFlashes ) BuildFlash( layer );
		view.MuzzleEmitters = emitters.ToArray();
		return view;

		GameObject Socket( string name )
		{
			model.CreateAttachments = true;
			var socket = model.GetAttachmentObject( name );
			if ( socket is null && model.Model.Bones.GetBone( name ) is { } bone )
			{
				model.CreateBoneObjects = true;
				socket = model.GetBoneObject( bone );
			}
			if ( socket is null ) throw new System.InvalidOperationException( $"Missing socket {name} on {model.Model.ResourcePath}" );
			return socket;
		}

		ParticleEffect BuildFlash( FirearmData.Flash flash )
		{
			if ( flash.Texture is null ) return null;
			var emitter = new GameObject( root, true, "Muzzle flash" ) { NetworkMode = NetworkMode.Never };
			var effect = emitter.AddComponent<ParticleEffect>();
			effect.MaxParticles = flash.Count;
			effect.Lifetime = new( flash.Life.x, flash.Life.y );
			effect.ApplyShape = true;
			effect.InitialScale = new( flash.Size.x * Units.InchesPerUnit, flash.Size.y * Units.InchesPerUnit );
			effect.Scale = Base.ParticleEmitterPrefab.SizeCurve( flash.Source, flash.Scale );
			var layer = flash.Source;
			if ( layer?.SpinParticles ?? flash.SpinRate.y != 0 )
			{
				effect.ApplyRotation = true;
				effect.InitialRoll = new( flash.Spin.x * 360, flash.Spin.y * 360 );
				effect.AngularVelocity = new() { Z = Base.ParticleEmitterPrefab.SpinSpeed( flash.SpinRate.x, flash.SpinRate.y, layer?.ReverseSpinChance.x ?? 0.5f ) };
			}
			effect.LocalSpace = layer is null || layer.CoordinateSystem == 1 ? 1 : 0;
			if ( layer is not null )
			{
				effect.Collision = layer.UseCollision;
				Base.EmitterVelocity.Apply( effect, layer, Units.InchesPerUnit );
				Base.EmitterColor.Apply( effect, layer, flash.Life.y, sprite: true );
			}
			if ( layer is not null ) Base.ParticleEmitterPrefab.ApplySheet( effect, layer );
			if ( flash.Rate > 0 )
			{
				emitter.Parent = Socket( view.Bone );
				emitter.LocalTransform = new Transform( view.Offset, data.MuzzleRotation );
				var bounds = layer?.Location ?? default;
				var source = Base.ParticleEmitterPrefab.AddEmitter( emitter, layer, Units.InchesPerUnit );
				emitter.LocalPosition += data.MuzzleRotation * bounds.Center * Units.InchesPerUnit;
				source.Enabled = false;
				if ( layer is not null ) source.Delay = new( layer.Delay.x, layer.Delay.y );
				source.Burst = 0;
				source.Rate = flash.Rate;
				source.Duration = flash.Count / flash.Rate;
				source.Loop = false;
				emitters.Add( source );
			}
			var sprite = emitter.AddComponent<ParticleSpriteRenderer>();
			sprite.Scale = Base.ParticleEmitterPrefab.SpriteScale;
			sprite.Sprite = GameResource.Load<Sprite>( $"mount://{Host.Ident}/{flash.SpritePath}" );
			sprite.Additive = layer is null || layer.DrawStyle != 1;
			sprite.Lighting = false;
			if ( layer is not null ) Base.ParticleEmitterPrefab.ApplyDirection( sprite, effect, layer );
			sprite.RenderOptions.Game = false;
			sprite.RenderOptions.Overlay = true;
			return effect;
		}
	}
}
