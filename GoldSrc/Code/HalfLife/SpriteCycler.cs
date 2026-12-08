using GoldSrc.Bsp;
using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed class SpriteCycler : Cycler, Component.IDamageable
{
	[Property] public SpriteEffect Sprite { get; set; }
	[Property] public SkinnedModelRenderer Studio { get; set; }
	[Property] public float FrameRate { get; set; }
	[Property] public int MaxFrame { get; set; }
	[Sync( SyncFlags.FromHost )] float Offset { get; set; }
	[Sync( SyncFlags.FromHost )] float Started { get; set; }
	[Sync( SyncFlags.FromHost )] bool Paused { get; set; }

	float Frame => MaxFrame > 1 ? (Offset + (Paused ? 0 : (Time.Now - Started) * FrameRate)) % MaxFrame : 0;

	internal static SpriteCycler Create( HalfLifeMount mount, Entity entity )
	{
		var name = entity.GetString( "model" );
		if ( string.IsNullOrEmpty( name ) ) return null;
		var rate = entity.GetFloat( "framerate" );
		if ( name.EndsWith( ".spr", System.StringComparison.OrdinalIgnoreCase ) )
		{
			if ( MapBuilder.CreateSprite( mount, entity, out var data ) is not { } sprite ) return null;
			sprite.StartOn = true;
			sprite.PlayOnce = false;
			sprite.FrameRate = 0;
			var box = sprite.GameObject.AddComponent<BoxCollider>();
			box.Static = true;
			box.Scale = data.HullSize;
			var cycler = sprite.GameObject.AddComponent<SpriteCycler>();
			cycler.Sprite = sprite;
			cycler.FrameRate = rate;
			cycler.MaxFrame = data.Groups.Count - 1;
			return cycler;
		}

		if ( mount.FindMountPath( name ) is not { } file ||
			Model.Load( $"mount://{mount.Ident}/{file}.vmdl" ) is not { IsError: false, AnimationCount: > 0 } model ) return null;
		var go = MapBuilder.CreatePoint( entity );
		var studio = go.AddComponent<SkinnedModelRenderer>();
		studio.Model = model;
		studio.UseAnimGraph = false;
		studio.Sequence.Name = model.GetAnimationName( 0 );
		studio.PlaybackRate = rate;
		MapBuilder.ApplyBody( studio, entity );
		var result = go.AddComponent<SpriteCycler>();
		result.Studio = studio;
		result.FrameRate = rate;
		// GoldSrc MODEL_FRAMES counts body variations for studio models.
		var variations = 1;
		foreach ( var part in model.Parts.All ) variations *= System.Math.Max( 1, part.Choices.Count );
		result.MaxFrame = variations - 1;
		return result;
	}

	protected override void OnStart()
	{
		if ( Networking.IsHost ) Started = Time.Now;
	}

	protected override void OnUpdate()
	{
		if ( MaxFrame <= 1 ) return;
		if ( Sprite.IsValid() ) Sprite.CurrentFrame = Frame;
		else if ( Studio.IsValid() && Studio.SceneModel.IsValid() && Studio.Sequence.Duration > 0 )
			Studio.Sequence.TimeNormalized = (Frame / 256f + Time.Now * FrameRate / Studio.Sequence.Duration) % 1;
	}

	public override void Trigger( GameObject activator = null )
	{
		if ( !Networking.IsHost || !CanTrigger ) return;
		Offset = Frame;
		Started = Time.Now;
		Paused = !Paused;
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( Networking.IsHost && CanTrigger && MaxFrame > 1 ) Offset = (Offset + 1) % MaxFrame;
	}
}
