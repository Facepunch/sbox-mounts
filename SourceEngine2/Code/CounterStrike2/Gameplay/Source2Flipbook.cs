using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
namespace SourceEngine2.CounterStrike2;

public sealed class Source2Flipbook : Component
{
	[Property] public List<Texture> Frames { get; set; } = [];
	[Property] public float FrameRate { get; set; } = 30;
	[Property] public bool Loop { get; set; }
	[Property] public Vector2 Origin { get; set; } = new( 0.5f, 0.5f );

	protected override void OnStart()
	{
		if ( Frames.Count == 0 || GetComponent<ParticleSpriteRenderer>() is not { } renderer )
			return;

		var sprite = Sprite.FromTextures( Frames, FrameRate );
		sprite.Animations[0].Origin = Origin;
		sprite.Animations[0].LoopMode = Loop ? Sprite.LoopMode.Loop : Sprite.LoopMode.None;
		renderer.Sprite = sprite;
	}
}
