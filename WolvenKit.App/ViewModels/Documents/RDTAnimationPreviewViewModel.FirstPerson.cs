using System;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using HelixToolkit.Wpf.SharpDX;
using Media3D = System.Windows.Media.Media3D;
using NMatrix = System.Numerics.Matrix4x4;
using NVector3 = System.Numerics.Vector3;

namespace WolvenKit.App.ViewModels.Documents;

/// <summary>
/// The first-person view: the camera on the rig's camera bone (fppCamera, in the player's FPP rigs), looking along it as
/// the game's camera does (its Y forward, its Z up), at the chosen field of view. Orbiting is off meanwhile; leaving it
/// puts the orbit camera back where it was.
/// </summary>
public partial class RDTAnimationPreviewViewModel
{
    /// <summary>The camera bone; -1 without one.</summary>
    private int _cameraJoint = -1;

    /// <summary>The orbit camera while in first person.</summary>
    private (Media3D.Point3D Position, Media3D.Vector3D Look, Media3D.Vector3D Up, double FieldOfView)? _orbitCamera;

    [ObservableProperty] private bool _hasCameraBone;

    [ObservableProperty] private bool _firstPerson;

    /// <summary>Horizontal, in degrees.</summary>
    [ObservableProperty] private double _firstPersonFieldOfView = 80;

    public double[] FieldOfViews { get; } = [60, 70, 80, 90, 100];

    /// <summary>Orbiting, panning and zooming the camera: not in first person.</summary>
    public bool CanOrbit => !FirstPerson;

    /// <summary>The rig's camera bone: fppCamera, else a bone named like a camera.</summary>
    private void FindCameraJoint()
    {
        var names = _joints.Select(j => j.Name ?? "").ToArray();
        _cameraJoint = Array.FindIndex(names, n => n.Equals("fppCamera", StringComparison.OrdinalIgnoreCase));
        if (_cameraJoint < 0)
        {
            _cameraJoint = Array.FindIndex(names, n => n.Contains("camera", StringComparison.OrdinalIgnoreCase));
        }

        HasCameraBone = _cameraJoint >= 0;
        if (!HasCameraBone && FirstPerson)
        {
            FirstPerson = false;
        }
    }

    partial void OnFirstPersonChanged(bool value)
    {
        OnPropertyChanged(nameof(CanOrbit));
        if (Camera is not PerspectiveCamera camera)
        {
            return;
        }

        if (value)
        {
            _orbitCamera = (camera.Position, camera.LookDirection, camera.UpDirection, camera.FieldOfView);
            UpdatePose();
        }
        else if (_orbitCamera is { } orbit)
        {
            camera.Position = orbit.Position;
            camera.LookDirection = orbit.Look;
            camera.UpDirection = orbit.Up;
            camera.FieldOfView = orbit.FieldOfView;
            _orbitCamera = null;
        }
    }

    partial void OnFirstPersonFieldOfViewChanged(double value) => UpdatePose();

    /// <summary>The camera on the camera bone, in first person.</summary>
    private void UpdateFirstPersonCamera()
    {
        if (!FirstPerson || _cameraJoint < 0 || _cameraJoint >= _world.Length || Camera is not PerspectiveCamera camera)
        {
            return;
        }

        var bone = _world[_cameraJoint];
        // the game's Y (forward) and Z (up) in the preview's axes: -Z and Y
        var forward = NVector3.TransformNormal(-NVector3.UnitZ, bone);
        var up = NVector3.TransformNormal(NVector3.UnitY, bone);
        if (forward.LengthSquared() < 1e-8f || up.LengthSquared() < 1e-8f)
        {
            return;
        }

        forward = NVector3.Normalize(forward);
        up = NVector3.Normalize(up);
        var position = bone.Translation;

        camera.Position = new Media3D.Point3D(position.X, position.Y, position.Z);
        camera.LookDirection = new Media3D.Vector3D(forward.X, forward.Y, forward.Z);
        camera.UpDirection = new Media3D.Vector3D(up.X, up.Y, up.Z);
        camera.FieldOfView = FirstPersonFieldOfView;
    }
}
