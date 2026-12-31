using System;

namespace SithEngine;

[Title( "Sith Spinner" )]
[Category( "Sith Engine" )]
[Icon( "rotate_right" )]
[Library( "sith_spinner" )]
public sealed class SithSpinner : Component
{
	[Property] public Angles AngularVelocity { get; set; }

	protected override void OnUpdate()
	{
		LocalRotation *= Rotation.From( AngularVelocity * Time.Delta );
	}
}
