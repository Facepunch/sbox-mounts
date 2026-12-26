using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

internal readonly record struct SpeederPanel( Model Model, Vector3 Hinge, Vector3 Axis );

// Four signed degrees fit in one host snapshot. Each peer owns only its
// renderers, so it never needs to simulate another pilot's controls.
internal static class SpeederPanels
{
	internal static int Angle( int pose, int index ) => unchecked((sbyte)(pose >> (8 * index)));

	// 477DCF–477FA7, Standard controls. A operates both brakes.
	internal static int Advance( int pose, float bank, PilotInput input, bool inhibited )
	{
		int lower = inhibited ? 0 : (input.Held( PilotKey.A ) ? 70 : 0) - (input.Held( PilotKey.Z ) ? 40 : 0);
		int Blend( int index, float target ) =>
			((int)((Angle( pose, index ) + target) * .5f) & 255) << (8 * index);
		return Blend( 0, Math.Clamp( 2*bank - 25, 0, 50 ) ) |
			Blend( 1, Math.Clamp( -2*bank - 25, 0, 50 ) ) | Blend( 2, lower ) | Blend( 3, lower );
	}

	internal static float MotorPitch( int pose, float pitch, float crashSeconds )
	{
		float total = pitch * 2;
		for ( int i = 0; i < 4; i++ ) total += Angle( pose, i );
		return .25f - total / 1440 + crashSeconds * .05f;
	}

	internal static void Bind( GameObject body, SpeederAssets assets, ModelRenderer[] renderers )
	{
		for ( int i = 0; i < 4; i++ )
		{
			var panel = assets.Panels[i];
			if ( !renderers[i].IsValid() )
			{
				string name = $"Spdr panel {66-i}";
				GameObject part = null;
				foreach ( var child in body.Children )
					if ( child.Name == name ) { part = child; break; }
				part ??= new GameObject( body, true, name );
				part.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
				renderers[i] = part.GetComponent<ModelRenderer>( true ) ?? part.AddComponent<ModelRenderer>();
			}
			renderers[i].LocalTransform = new( panel.Hinge, Rotation.Identity );
			renderers[i].Model = panel.Model;
		}
	}

	internal static void Show( int pose, SpeederPanel[] panels, ModelRenderer[] renderers, bool visible )
	{
		if ( panels == null ) return;
		for ( int i = 0; i < 4; i++ )
		{
			var part = renderers[i];
			if ( !part.IsValid() ) continue;
			if ( part.Enabled != visible ) part.Enabled = visible;
			if ( !visible ) continue;
			var rotation = Rotation.FromAxis( panels[i].Axis, Angle( pose, i ) );
			if ( part.LocalRotation != rotation ) part.LocalRotation = rotation;
		}
	}
}
