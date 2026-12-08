using System;
using System.Numerics;
using Ab4d.SharpEngine.Cameras;
using Ab4d.SharpEngine.Common;
using Ab4d.SharpEngine.Materials;
using Ab4d.SharpEngine.SceneNodes;
using Ab4d.SharpEngine.Transformations;
#if BROWSER
using Ab4d.SharpEngine.WebGL;
#else
using Ab4d.SharpEngine.AvaloniaUI;
#endif
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Colors = Avalonia.Media.Colors;

namespace Ab4d.SharpEngine.Samples.AvaloniaUI.CrossPlatform.Views
{
    public partial class MainView : UserControl
    {
        private GroupNode? _groupNode;

#if !BROWSER
        private GesturesCameraController? _cameraController;
#endif

        private readonly SharpEngineSceneView MainSceneView;

        private TargetPositionCamera? _targetPositionCamera;

        private int _newObjectsCounter;
        
        private ModelNode? _lastHitModelNode;

        private WireBoxNode? _selectedWireBoxNode;

        
        public MainView()
        {
            // We need to call SetLicense in the entry assembly.
            // Therefore, this call is moved to Android/MainActivity.cs, Desktop/Program.cs, iOS/Main.cs and Browser/Program.cs
            //// Ab4d.SharpEngine Samples License can be used only for Ab4d.SharpEngine samples.
            //// To use Ab4d.SharpEngine in your project, get a license from ab4d.com/trial or ab4d.com/purchase 
            //Ab4d.SharpEngine.Licensing.SetLicense(licenseOwner: "AB4D",
            //                                      licenseType: "SamplesLicense",
            //                                      license: "5B53-8A17-DAEB-5B03-3B90-DD5B-958B-CA4D-0B88-CE79-FBB4-6002-D9C9-19C2-AFF8-1662-B2B2");

            InitializeComponent();

            // The SharpEngineSceneView is created in code because the same file is used for the desktop and for the browser version
            // (they use different SharpEngineSceneView classes that cannot be referenced from a shared xaml file).
            //
            // The PresentationType property defines how the rendered 3D scene is shown by the UI framework.
            // It must be set before the SharpEngineSceneView is initialized (before it is loaded) - this can be done by the constructor parameter.
            //
            // Desktop and mobile devices (Windows, Linux, macOS, Android, iOS):
            //
            // - SharedTexture is the default presentation type. The 3D scene is rendered by Vulkan to a texture that is shared with Avalonia, so the rendered image
            //   stays on the graphics card (it is not copied to the main memory). This is the fastest presentation type that is supported by Avalonia.
            //   It can be combined with other Avalonia controls (for example the buttons can be shown on top of the 3D scene).
            //   It requires that Avalonia can share textures with Vulkan (for example it is not supported when Avalonia is using some other graphics backend or
            //   when SharpEngine uses a different graphics card than Avalonia).
            //
            // - WriteableBitmap is used as a fallback when SharedTexture is not supported (the PresentationTypeChanged event is then triggered).
            //   The rendered image is copied from the graphics card to the main memory and then to Avalonia's WriteableBitmap, so this is slower,
            //   but it works everywhere and can also be combined with other Avalonia controls.
            //
            // - OverlayTexture is not supported by Avalonia on desktop or mobile devices (setting the PresentationType property throws an exception,
            //   and when it is passed to the constructor, then WriteableBitmap is used as a fallback and the PresentationTypeChanged event is triggered).
            //
            //
            // Browser (WebAssembly):
            //
            // - WriteableBitmap is the default presentation type. WebGL renders to an OffscreenCanvas that has the same size as the control.
            //   After each frame the rendered image is read from the WebGL back buffer (this stalls the GPU pipeline), flipped and copied to a WriteableBitmap
            //   that is then shown by the control. This is the slowest presentation type, but the 3D scene is a part of Avalonia's visual tree: it is
            //   correctly ordered with other controls (controls, popups, tooltips and context menus can be shown on top of it), it can be clipped, transformed (rotated, scaled)
            //   and it can have opacity, effects and any other property that is supported by Avalonia.
            //
            // - OverlayTexture is faster because WebGL renders directly to a canvas element that is created in the browser's DOM on top of Avalonia's canvas
            //   (no copying of the rendered image). The position, size, visibility, opacity and clipping (by parents with ClipToBounds) of the canvas are updated
            //   from the SharpEngineSceneView control. Because the canvas is not part of Avalonia's visual tree, there are the following limitations:
            //   the 3D scene is always shown on top of all Avalonia content (other controls, popups and tooltips cannot be shown over it),
            //   only translation is applied (rotation, scaling, skew, effects and opacity masks are ignored), clipping is rectangular, and
            //   the position is updated with a small delay when the control is moved (for example when animating or scrolling).
            //   Pointer events work as with other presentation types (the canvas is not hit-testable, so Avalonia's pointer events are raised).
            //   Transparent parts of the 3D scene show the Avalonia content that is under the canvas.
            //
            // - SharedTexture is not supported in the browser.
            //
            // See also the remarks of the SharpEngineSceneView class for the browser for more info.

            // By default the PresentationType is not set (SharedTexture on Desktop or mobile and WriteableBitmap in the browser):
            MainSceneView = new SharpEngineSceneView();

            // To use OverlayTexture in the browser, uncomment the following lines.
            // Note that this is supported only in the browser - on Desktop or mobile devices OverlayTexture is not available.
            // Because the overlay canvas covers the Avalonia controls that are in the same area, the margin is used here to prevent covering the info text and the action buttons.
            // MainSceneView = new SharpEngineSceneView(PresentationTypes.OverlayTexture);
            // MainSceneView.BackgroundColor = Avalonia.Media.Colors.Yellow;
            // RootBorder.Margin = new Avalonia.Thickness(100, 0, 200, 50);
            
            RootBorder.Child = MainSceneView;

            // In case when GpuDevice cannot be created, show an error message
            // If this is not handled by the user, then SharpEngineSceneView will show its own error message
            MainSceneView.GpuDeviceCreationFailed += delegate (object sender, DeviceCreateFailedEventArgs args)
            {
                ShowDeviceCreateFailedError(args.Exception); // Show error message
                args.IsHandled = true;                       // Prevent showing error by SharpEngineSceneView
            };

            MainSceneView.GpuDeviceCreated += (sender, args) =>
            {
                var sharpEngineVersion = typeof(SceneView).Assembly.GetName().Version ?? new Version(0, 0, 0);
                InfoText.Text = $"Using Ab4d.SharpEngine v{sharpEngineVersion.Major}.{sharpEngineVersion.Minor}.{sharpEngineVersion.Build}";
            };

            CreateTestScene();
            SetupMouseCameraController();

            MainSceneView.PointerMoved += OnPointerMoved;
            MainSceneView.PointerExited += OnPointerExited;

            if (OperatingSystem.IsAndroid())
                this.Loaded += (sender, args) => MainSceneView.RenderScene(); // Temp workaround for Android: render the scene after the control is loaded (otherwise the first frame is not rendered).

            this.Unloaded += (sender, args) => MainSceneView.Dispose();
        }

        private void SetupMouseCameraController()
        {
            _targetPositionCamera = new TargetPositionCamera()
            {
                Heading = -40,
                Attitude = -30,
                Distance = 500,
                ViewWidth = 500,
                TargetPosition = new Vector3(0, 0, 0),
                ShowCameraLight = ShowCameraLightType.Always
            };

            MainSceneView.SceneView.Camera = _targetPositionCamera;

#if BROWSER
            // In the browser the pointer events are forwarded by the SharpEngineSceneView to the PointerCameraController
            MainSceneView.AddPointerCameraController(
                rotateCameraConditions: PointerAndKeyboardConditions.LeftPointerButtonPressed,
                moveCameraConditions: PointerAndKeyboardConditions.LeftPointerButtonPressed | PointerAndKeyboardConditions.ControlKey,
                quickZoomConditions: PointerAndKeyboardConditions.LeftPointerButtonPressed | PointerAndKeyboardConditions.RightPointerButtonPressed, // quick zoom is disabled by default
                zoomMode: CameraZoomMode.PointerPosition,
                rotateAroundPointerPosition: true);
#else
            // Create GesturesCameraController that is defined in Common folder.
            // It can also recognize pinch and scroll gestures.
            _cameraController = new GesturesCameraController(MainSceneView)
            {
                RotateCameraConditions = PointerAndKeyboardConditions.LeftPointerButtonPressed,                                                          // this is already the default value but is still set up here for clarity
                MoveCameraConditions   = PointerAndKeyboardConditions.LeftPointerButtonPressed | PointerAndKeyboardConditions.ControlKey,
                QuickZoomConditions    = PointerAndKeyboardConditions.LeftPointerButtonPressed | PointerAndKeyboardConditions.RightPointerButtonPressed, // quick zoom is disabled by default
                
                ZoomMode = CameraZoomMode.PointerPosition,
                RotateAroundPointerPosition = true,

                IsPinchGestureEnabled         = true,
                IsScrollGestureEnabled        = true,
                RotateCameraWithScrollGesture = true,   // When true, then dragging with one finger will rotate the camera (this is the default)
                RotateWithPinchGesture        = false,  // When true, we can rotate the camera with two fingers (false by default)
            };
#endif
        }

        private void CreateTestScene()
        {
            var planeModelNode = new PlaneModelNode(centerPosition: new Vector3(0, 0, 0), 
                                                    size: new Vector2(400, 300), 
                                                    normal: new Vector3(0, 1, 0), 
                                                    heightDirection: new Vector3(0, 0, -1), 
                                                    name: "BasePlane")
            {
                Material = StandardMaterials.Gray,
                BackMaterial = StandardMaterials.Black
            };

            MainSceneView.Scene.RootNode.Add(planeModelNode);

            // Create a GroupNode that will group all created objects
            _groupNode = new GroupNode("GroupNode");
            _groupNode.Transform = new StandardTransform(translateX: 50, translateZ: 30);
            MainSceneView.Scene.RootNode.Add(_groupNode);
            
            for (int i = 1; i <= 8; i++)
            {
                var boxModel3D = new BoxModelNode($"BoxModel3D_{i}")
                {
                    Position = new Vector3(-240 + i * 40, 5, 50),
                    PositionType = PositionTypes.Bottom,
                    Size = new Vector3(30, 20, 50),
                    Material = new StandardMaterial(new Color3(1f, i * 0.0625f + 0.5f, i * 0.125f)), // orange to white
                };

                _groupNode.Add(boxModel3D);


                var sphereModel3D = new SphereModelNode($"SphereModel3D_{i}")
                {
                    CenterPosition = new Vector3(-240 + i * 40, 20, -10),
                    Radius = 15,
                    Material = new StandardMaterial(new Color3(1f, i * 0.0625f + 0.5f, i * 0.125f)), // orange to white
                };

                _groupNode.Add(sphereModel3D);
            }
        }
        
        private void OnPointerMoved(object? sender, PointerEventArgs e)
        {
            if (!(HitTestingCheckBox.IsChecked ?? false))
                return;
            
            // Select hit object by rendering a WireBoxNode around it
            var position = e.GetPosition(MainSceneView);
            var rayHitTestResult = MainSceneView.SceneView.GetClosestHitObject((float)position.X, (float)position.Y);

            if (rayHitTestResult != null && rayHitTestResult.HitSceneNode is ModelNode hitModelNode)
            {
                if (hitModelNode != _lastHitModelNode)
                {
                    _lastHitModelNode = hitModelNode;
                    var boundingBox = hitModelNode.WorldBoundingBox;

                    if (_selectedWireBoxNode == null)
                    {
                        _selectedWireBoxNode ??= new WireBoxNode("SelectionWireBox")
                        {
                            PositionType = PositionTypes.Center,
                            LineThickness = 2,
                            LineColor = Ab4d.SharpEngine.Common.Colors.Red,
                            DepthBias = 0.001f
                        };
                        
                        MainSceneView.Scene.RootNode.Add(_selectedWireBoxNode);
                    }
                    else
                    {
                        _selectedWireBoxNode.Visibility = SceneNodeVisibility.Visible;
                    }
                    
                    _selectedWireBoxNode.Position = boundingBox.GetCenterPosition();
                    _selectedWireBoxNode.Size = boundingBox.GetSize();
                }
            }
            else
            {
                if (_selectedWireBoxNode != null)
                    _selectedWireBoxNode.Visibility = SceneNodeVisibility.Hidden;

                _lastHitModelNode = null;
            }
        }
        
        private void OnPointerExited(object? sender, PointerEventArgs e)
        {
            if (_selectedWireBoxNode != null)
                _selectedWireBoxNode.Visibility = SceneNodeVisibility.Hidden;
            
            _lastHitModelNode = null;
        }

        private void ShowDeviceCreateFailedError(Exception ex)
        {
            var errorTextBlock = new TextBlock()
            {
                Text = "Error creating VulkanDevice:\r\n" + ex.Message,
                Foreground = Brushes.Red,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            };

            RootGrid.Children.Add(errorTextBlock);
        }


        private void AddNewButton_OnClick(object sender, RoutedEventArgs e)
        {
            if (_groupNode == null)
                return;

            var boxModel3D = new BoxModelNode($"BoxModel3D_{_newObjectsCounter}")
            {
                Position = new Vector3(-140, _newObjectsCounter * 30 + 20, -100),
                Size = new Vector3(50, 20, 50),
                Material = StandardMaterials.Gold,
            };

            _groupNode.Add(boxModel3D);

            _newObjectsCounter++;
        }
        
        private void RemoveButton_OnClick(object sender, RoutedEventArgs e)
        {
            if (_groupNode == null || _groupNode.Count == 0)
                return;

            _groupNode.RemoveAt(_groupNode.Count -1);

            if (_newObjectsCounter > 0)
                _newObjectsCounter--;
        }

        private void ChangeBackgroundButton_OnClick(object sender, RoutedEventArgs e)
        {
            if (MainSceneView == null)
                return;

            MainSceneView.BackgroundColor = Color.FromRgb((byte)Random.Shared.Next(256), (byte)Random.Shared.Next(256), (byte)Random.Shared.Next(256));
        }
        
        private void ChangeMaterial1Button_OnClick(object sender, RoutedEventArgs e)
        {
            if (_groupNode == null || _groupNode.Count == 0)
                return;

            var index = Random.Shared.Next(_groupNode.Count - 1);

            if (_groupNode[index] is ModelNode modelNode)
            {
                if (modelNode.Material is StandardMaterial standardMaterial)
                    standardMaterial.DiffuseColor = new Color3(Random.Shared.NextSingle(), Random.Shared.NextSingle(), Random.Shared.NextSingle());
            }
        }
        
        private void ChangeMaterial2Button_OnClick(object sender, RoutedEventArgs e)
        {
            if (_groupNode == null || _groupNode.Count == 0)
                return;

            var index = Random.Shared.Next(_groupNode.Count - 1);

            if (_groupNode[index] is ModelNode modelNode)
            {
                var randomColor = new Color3(Random.Shared.NextSingle(), Random.Shared.NextSingle(), Random.Shared.NextSingle());
                modelNode.Material = new StandardMaterial(randomColor);
            }
        }
    }
}