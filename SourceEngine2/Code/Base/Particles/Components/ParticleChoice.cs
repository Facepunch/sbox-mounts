using Sandbox;
using System;
using System.Collections.Generic;

namespace SourceEngine2.Base;

/// <summary>Enable a random subset of child effects once per instance, without replacement.</summary>
[Hide]
sealed class ParticleChoice : Component
{
	[Property] public List<GameObject> Options { get; set; } = [];
	[Property] public int Count { get; set; }

	protected override void OnAwake()
	{
		var remaining = Count;
		for ( int i = 0; i < Options.Count; i++ )
		{
			var left = Options.Count - i;
			var selected = remaining >= left || (remaining > 0 && Random.Shared.Next( left ) < remaining);
			Options[i].Enabled = selected;
			if ( selected ) remaining--;
		}
	}
}
