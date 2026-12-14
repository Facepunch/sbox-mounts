using Sandbox;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace SourceEngine2.Base;

// Hammer stores a ragdoll's resting pose in model space. Apply it once, without starting a simulation.
[Hide]
sealed class ModelPose : Component, Component.ExecuteInEditor
{
	[Property] public Dictionary<string, Transform> Bones { get; set; }

	protected override void OnEnabled()
	{
		if ( Bones is null || GetComponent<SkinnedModelRenderer>() is not { } renderer ) return;
		foreach ( var (name, transform) in Bones )
			if ( renderer.Model?.Bones.GetBone( name ) is { } bone ) renderer.SetBoneTransform( bone, transform );
	}

	internal static Dictionary<string, Transform> Read( string pose )
	{
		var bones = new Dictionary<string, Transform>();
		Span<float> values = stackalloc float[7];
		foreach ( var part in pose.AsSpan().Split( ';' ) )
		{
			var entry = pose.AsSpan()[part].Trim();
			var colon = entry.IndexOf( ':' );
			if ( colon < 1 ) continue;
			var fields = entry[(colon + 1)..];
			int count = 0;
			foreach ( var field in fields.Split( ' ' ) )
			{
				if ( fields[field].IsEmpty ) continue;
				if ( !float.TryParse( fields[field], NumberStyles.Float, CultureInfo.InvariantCulture, out var value ) || !float.IsFinite( value ) ) break;
				values[count++] = value;
				if ( count == values.Length ) break;
			}
			if ( count != values.Length ) continue;
			var rotation = new Rotation( values[3], values[4], values[5], values[6] );
			bones[entry[..colon].Trim().ToString()] = new Transform( new Vector3( values[0], values[1], values[2] ), rotation );
		}
		return bones;
	}
}
