// This is a JavaScript that is used for communication between JavaScript and Ab4d.SharpEngine for the browser.
// It initializes the WebGL context for the canvas and is used to report when the size of the canvas is changed,
// and to subscribe to mouse and touch events on the canvas.

let isLogging = false; // Set this to true to write log messages from javascript to console. This can be also set from CanvasInterop by setting IsLoggingJavaScript to true.

let initialCanvas;
let interop;
let spector;
let resizeObserver;
let canvasToDisplaySizeMap;
let offscreenCanvases = new Map(); // OffscreenCanvas is not in the DOM, so we need to store it by canvasId (this is used for example when Avalonia shows the rendered image by itself)
let overlayCanvases = new Map(); // Canvas elements that are created and positioned on top of another canvas (for example on top of Avalonia's canvas) - the value is an object with canvas and its last bounds
let isOverlayWindowEventsSubscribed = false;
let isUpdating = false;
let isPinchZooming = false;

export async function initInteropAsync(canvasInteropAssemblyName) {
    log("initInteropAsync");

    const dotnet = globalThis.getDotnetRuntime(0);

    var config = dotnet.getConfig();
    //var exports = await dotnet.getAssemblyExports(config.mainAssemblyName);
    //var exports = await dotnet.getAssemblyExports("Ab4d.SharpEngine.Samples.AvaloniaUI.CrossPlatform");
    var exports = await dotnet.getAssemblyExports(canvasInteropAssemblyName ?? config.mainAssemblyName);

    //IMPORTANT:
    //If we change the namespace or class name of the Ab4d.SharpEngine.WebGL.CanvasInterop,
    //then we also need to change the following line:
    interop = exports.Ab4d.SharpEngine.WebGL.CanvasInterop;

    log(".Net interop with CanvasInterop initialized");
}

// Initializes WebGL for a canvas element that is defined in the DOM (html or razor file).
// The size of the canvas is read from the DOM and is automatically updated when the size of the canvas element is changed.
export function initWebGLCanvas(canvasId, useMSAA, preserveDrawingBuffer, subscribeMouseEvents, subscribeRequestAnimationFrame, preventShowingContextMenu, enableJavaScriptLogging) {
    if (enableJavaScriptLogging)
        isLogging = true; // if enableJavaScriptLogging is false, then do not override if isLogging is set to true here

    log("initWebGLCanvas canvasId:" + canvasId);

    const canvas = globalThis.document.getElementById(canvasId);

    return initWebGLCanvasInt(canvasId, canvas, false, useMSAA, preserveDrawingBuffer, subscribeMouseEvents, subscribeRequestAnimationFrame, preventShowingContextMenu);
}

// Creates an OffscreenCanvas (not connected to the DOM) with the specified size (in pixels) and initializes WebGL for it.
// This can be called multiple times with different canvasId to create multiple offscreen canvases.
// The offscreen canvas does not provide pointer events and its size is not automatically updated.
// The size can be changed by calling resizeOffscreenCanvas.
// The drawing buffer is not preserved - the rendered image needs to be read right after the scene is rendered.
export function initWebGLOffscreenCanvas(canvasId, width, height, useMSAA, enableJavaScriptLogging) {
    if (enableJavaScriptLogging)
        isLogging = true;

    log("initWebGLOffscreenCanvas canvasId:" + canvasId + " " + width + " x " + height);

    if (offscreenCanvases.has(canvasId)) {
        var errorMessage = "Offscreen canvas with the same id already exists: " + canvasId;
        logError(errorMessage);
        return errorMessage;
    }

    const canvas = new OffscreenCanvas(Math.max(1, width), Math.max(1, height));
    offscreenCanvases.set(canvasId, canvas);

    const result = initWebGLCanvasInt(canvasId, canvas, true, useMSAA, false, false, false, false);

    if (!result.startsWith("OK:"))
        offscreenCanvases.delete(canvasId); // initialization failed

    return result;
}

// Common initialization for canvas from the DOM and for the OffscreenCanvas.
function initWebGLCanvasInt(canvasId, canvas, isOffscreenCanvas, useMSAA, preserveDrawingBuffer, subscribeMouseEvents, subscribeRequestAnimationFrame, preventShowingContextMenu) {
    var dpi = window.devicePixelRatio || 1.0;

    if (canvas)
    {
        let webglVersion;

        var context = canvas.getContext('webgl2', { antialias: useMSAA, preserveDrawingBuffer: preserveDrawingBuffer });
        
        if (context) {
            webglVersion = "2";
        }
        else {
            context = canvas.getContext('webgl', { antialias: useMSAA, preserveDrawingBuffer: preserveDrawingBuffer });

            if (context) {
                logWarn("WebGL 2.0 is not supported. Using WebGL 1.0 but some features may not work.");
                webglVersion = "1";
            }
            else {
                var errorMessage = "WebGL 1.0 is not supported";
                logError(errorMessage);
                return errorMessage;
            }
        }

        if (!initialCanvas)
            initialCanvas = canvas;

        canvas.addEventListener("webglcontextlost",
            function (e) {
                logError("WebGL context lost for " + canvasId);
                if (interop)
                    interop.OnContextLostJsCallback(canvasId);
            }, false
        );
        

        const dotnet = globalThis.getDotnetRuntime(0);
        dotnet.Module["canvas"] = canvas; // This is required to be able to create WebGL context (call EGL.CreateContext)
        dotnet.Module["context"] = context; // For image loading

        var displayWidth, displayHeight;

        if (isOffscreenCanvas) // OffscreenCanvas is not in the DOM: no layout size, resize observing or DOM events
        {
            displayWidth  = canvas.width;
            displayHeight = canvas.height;
        }
        else
        {
            var rect = canvas.getBoundingClientRect(); // This will get the size in float values without rounding (as with clientWidth/clientHeight)
            displayWidth  = Math.round(rect.width * dpi);
            displayHeight = Math.round(rect.height * dpi);

            // Make the size of canvas back buffers the correct size
            canvas.width = displayWidth;
            canvas.height = displayHeight;

            // Start observing the canvas size changes
            // ResizeObserver is more accurate than other methods - see https://webglfundamentals.org/webgl/lessons/webgl-resizing-the-canvas.html
            if (!resizeObserver)
                resizeObserver = new ResizeObserver(onResize);

            resizeObserver.observe(canvas); // use default: { box: 'content-box' });

            // We use a Map to store the current display size of the canvas.
            if (!canvasToDisplaySizeMap)
                canvasToDisplaySizeMap = new Map();

            canvasToDisplaySizeMap.set(canvas, [displayWidth, displayHeight]); // Set initial size

            subscribeBrowserEventsInt(canvas, subscribeMouseEvents, subscribeRequestAnimationFrame, preventShowingContextMenu);
        }

        // Return the size as a string in format: "OK:width;height;dpiScale"
        // It is not possible (at least in .Net 9) to pass an objects for JS to .Net
        // It was possible to encode width and height into an int, but we also need dpiScale,
        // so we need to pass it as a string
        return `OK:v${webglVersion};${displayWidth};${displayHeight};${dpi}`;
    }
    else
    {
        var errorMessage = "Canvas not found: " + canvasId;
        console.error(errorMessage);
        return errorMessage;
    }
}

export function loadTextFile(canvasId, url) {
    log("loadTextFile: start loading " + url);

    fetch(url, { mode: 'cors' })
        .then(response => {
            if (!response.ok) {
                log(`loadTextFile: HTTP error loading '${url}': ${response.status}`);
                if (interop)
                    interop.OnTextFileLoaded(canvasId, url, null, `HTTP error! Status: ${response.status}`);
            }
            else {
                return response.text();
            }
        })
        .then(text => {
            if (interop && text) {
                log("loadTextFile: text loaded: " + url);
                interop.OnTextFileLoaded(canvasId, url, text, null);
            }
        })
        .catch(error => {
            log(`loadTextFile: error loading '${url}': ${error.message}`);
            if (interop)
                interop.OnTextFileLoaded(canvasId, url, null, error.message);
        });
}

export function loadBinaryFile(canvasId, url) {
    log("loadBinaryFile: start loading " + url);

    fetch(url, { mode: 'cors' })
        .then(response => {
            if (!response.ok) {
                if (interop)
                    interop.OnBinaryFileLoaded(canvasId, url, null, `HTTP error! Status: ${response.status}`);
            }
            else {
                return response.arrayBuffer();
            }
        })
        .then(buffer => {
            if (interop && buffer) {
                log("loadBinaryFile: file loaded: " + url);
                const byteArray = new Uint8Array(buffer);
                interop.OnBinaryFileLoaded(canvasId, url, byteArray, null);
            }
        })
        .catch(error => {
            log(`loadBinaryFile: error loading '${url}': ${error.message}`);
            if (interop)
                interop.OnBinaryFileLoaded(canvasId, url, null, error.message);
        });
}

export async function loadImageBytes(canvasId, url) {
    var loggedUrl = url.startsWith("data:") ? "base64 encoded data" : url; // prevent logging the whole base64 string in case of data url
    log("loadImageBytes: start loading " + loggedUrl);
    
    if (!createImageBitmap || typeof OffscreenCanvas === "undefined") {
        // Before Safari 16.4 (2024-03-27)
        await loadImageBytesOldWay(canvasId, url);
        return;
    }

    const response = await fetch(url, { mode: 'cors' });
    if (!response.ok) {
        if (interop)
            interop.OnImageBytesLoaded(canvasId, url, 0, 0, null, 'Image could not be fetched, url: ' + loggedUrl);

        return;
    }

    log("loadImageBytes: Image loaded: " + loggedUrl);

    try {
        const blob = await response.blob();
        await loadImageBytesFromBlob(blob, canvasId, url);
    }
    catch (ex) {
        let message = `loadImageBytes: error decoding image '${loggedUrl}': ${ex.message}`;
        log(message);

        if (interop)
            interop.OnImageBytesLoaded(canvasId, url, 0, 0, null, message);
    }
}

// imageBytes should be Uint8Array
// mimeType should be: 'image/png' or 'image/jpeg' or other supported image type
export async function createImageFromBytes(canvasId, imageBytes, mimeType, imageName) {
    log("createImageFromBytes: start creating " + imageName);

    // 1. Create a Blob from the array
    const blob = new Blob([imageBytes], { type: mimeType }); 

    await loadImageBytesFromBlob(blob, canvasId, imageName);
}

async function loadImageBytesFromBlob(blob, canvasId, url) {
    try {
        const bitmap = await createImageBitmap(blob, { premultiplyAlpha: 'none' }); // note: using premultiply does not work reliably, so we need to do that after the bitmap is loaded

        let imageBytes = null;

        // WebGL/WebGL2 codepath: create texture from loaded bitmap, attach to framebuffer, and read pixels.
        // Avoids the issues with alpha pre-multiplication, and preserves RGB values where alpha is 0.
        const dotnet = globalThis.getDotnetRuntime(0);
        const gl = dotnet.Module["context"]; // Set in initWebGLCanvas()

        if (gl) {
            log("loadImageBytes: Retrieving pixel data via WebGL2/WebGL canvas context...");

            gl.activeTexture(gl.TEXTURE0);
            let texture = gl.createTexture();
            gl.bindTexture(gl.TEXTURE_2D, texture);
            gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, bitmap);

            const framebuffer = gl.createFramebuffer();
            gl.bindFramebuffer(gl.FRAMEBUFFER, framebuffer);
            gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, texture, 0);

            if (gl.checkFramebufferStatus(gl.FRAMEBUFFER) === gl.FRAMEBUFFER_COMPLETE) {
                imageBytes = new Uint8Array(bitmap.width * bitmap.height * 4);
                gl.readPixels(0, 0, bitmap.width, bitmap.height, gl.RGBA, gl.UNSIGNED_BYTE, imageBytes);
            }

            gl.bindTexture(gl.TEXTURE_2D, null);
            gl.bindFramebuffer(gl.FRAMEBUFFER, null);

            gl.deleteFramebuffer(framebuffer);
            gl.deleteTexture(texture);
        } else {
            // Fallback via 2D canvas. Although bitmap is loaded with premultiplyAlpha='none' setting,
            // the roundtrip of drawImage() and getImageData() involves composition with premultiplied
            // alpha. It seems that the data is then un-multiplied post-hoc, but this is lossy; most
            // noticeably, RGB values at A=0 are lost (i.e., become 0).
            log("loadImageBytes: Retrieving pixel data via fallback 2D canvas context...");

            const canvas = new OffscreenCanvas(bitmap.width, bitmap.height);
            const ctx = canvas.getContext('2d');
            ctx.drawImage(bitmap, 0, 0);

            const imageData = ctx.getImageData(0, 0, bitmap.width, bitmap.height);
            const data = Array.from(imageData.data);
            imageBytes = new Uint8Array(data);
        }

        log("loadImageBytes: image byte array retrieved: " + url);

        if (interop)
            interop.OnImageBytesLoaded(canvasId, url, bitmap.width, bitmap.height, imageBytes, null);
    }
    catch (ex) {
        let message = `loadImageBytes: error decoding image '${url}': ${ex.message}`;
        log(message);

        if (interop)
            interop.OnImageBytesLoaded(canvasId, url, 0, 0, null, message);
    }
}

async function loadImageBytesOldWay(canvasId, url) {

    const image = new Image();
    image.src = url;

    let data;
    let width, height;

    try {
        await image.decode();

        log("image loaded by using Image: " + url);

        const canvas = document.createElement('canvas');
        const ctx = canvas.getContext('2d');

        width = image.width;
        height = image.height;

        canvas.width = width;
        canvas.height = height;
        ctx.drawImage(image, 0, 0);
        // Get all pixels
        const imageData = ctx.getImageData(0, 0, width, height);
        data = Array.from(imageData.data); // Length = width * height * 4

        log("image byte array retrieved: " + url);

        if (interop)
            interop.OnImageBytesLoaded(canvasId, url, width, height, data, null);
    }
    catch (ex)
    {
        let message = "Error loading " + url + ": " + ex.message;
        log(message);

        if (interop)
            interop.OnImageBytesLoaded(canvasId, url, 0, 0, null, message);
    }
}

// NOTE:
// We cannot subscribe to mouse events in SetWebGLCanvas because this requires async method
// because we need to call "await getAssemblyExports" (without await the exports are empty).
// But if SetWebGLCanvas is async then it returns no result to .Net and we get an error that "result is not a string".
// Therefore, we require two methods: SetWebGLCanvas and SubscribeBrowserEvents
export function subscribeBrowserEvents(canvasId, subscribeMouseEvents, subscribeRequestAnimationFrame) {
    log("subscribeBrowserEvents canvasId:" + canvasId);

    let canvas = getCanvas(canvasId);
    subscribeBrowserEventsInt(canvas, subscribeMouseEvents, subscribeRequestAnimationFrame);
}

export function unsubscribeBrowserEvents(canvasId, unsubscribeMouseEvents, unsubscribeRequestAnimationFrame) {
    log("unsubscribeBrowserEvents canvasId:" + canvasId);

    if (!interop)
        return;

    if (unsubscribeMouseEvents)
    {
        const canvas = getCanvas(canvasId);

        if (canvas) {
            canvas.removeEventListener("pointermove", pointerMove, false);
            canvas.removeEventListener("pointerdown", pointerDown, false);
            canvas.removeEventListener("pointerup", pointerUp, false);
            canvas.removeEventListener("touchstart", touchStart, false);
            canvas.removeEventListener("touchmove", touchMove, false);
            canvas.removeEventListener("touchend", touchEnd, false);
            canvas.removeEventListener("wheel", mouseWheel, false);

            log("mouse events unsubscribed");
        }
    }

    if (unsubscribeRequestAnimationFrame)
        isUpdating = false;
}

export function startSpectorCapture(canvasId) {
    log("startSpectorCapture:" + canvasId);

    const canvas = getCanvas(canvasId);

    if (!spector) {
        if (typeof SPECTOR === "undefined")
            return false;

        spector = new SPECTOR.Spector();
    }

    spector.displayUI();
    spector.startCapture(canvas, 100000); // 100000 is the max amount of commands to capture
    return true;
}

export function stopSpectorCapture() {
    log("stopSpectorCapture");

    if (spector)
        spector.stopCapture();
}

export function setCursorStyle(canvasId, cursorStyle) {
    log("setCursorStyle canvasId:" + canvasId + " to " + cursorStyle);

    const canvas = getCanvas(canvasId);

    if (canvas && canvas.style) // OffscreenCanvas does not have style
        canvas.style.cursor = cursorStyle;
}

// Changes the size of the OffscreenCanvas (the size is in pixels). Setting the width and height also clears the drawing buffer.
// Returns true when the canvas was found. DOM canvas elements are resized automatically (see onResize), so they are not changed here.
export function resizeOffscreenCanvas(canvasId, width, height) {
    log("resizeOffscreenCanvas canvasId:" + canvasId + " to " + width + " x " + height);

    const canvas = offscreenCanvases.get(canvasId);

    if (!canvas)
        return false;

    if (canvas.width !== width)
        canvas.width = width;

    if (canvas.height !== height)
        canvas.height = height;

    return true;
}

// Creates a canvas element that is shown on top of the Avalonia's canvas (and all other Avalonia content) and sets its id to canvasId.
// The left, top, width and height are in css pixels (device independent pixels in Avalonia) and are relative to the top-left corner of the Avalonia's canvas.
// After this call the canvas can be used as any other canvas from the DOM (call initWebGLCanvas to initialize the WebGL).
// The position and size of the canvas can be then updated by calling setOverlayCanvasBounds.
// Returns true when the canvas was created.
export function createOverlayCanvas(canvasId, left, top, width, height) {
    log("createOverlayCanvas canvasId:" + canvasId);

    if (overlayCanvases.has(canvasId) || globalThis.document.getElementById(canvasId)) {
        logError("Cannot create overlay canvas because an element with the same id already exists: " + canvasId);
        return false;
    }

    const canvas = globalThis.document.createElement("canvas");
    canvas.id = canvasId;

    // position: fixed is used so the position does not depend on the layout of the parent elements (the left and top are then calculated from the position of the Avalonia's canvas).
    // pointer-events: none disables hit-testing on the canvas, so all pointer events (mouse, touch, pen and wheel) go through the canvas to the Avalonia's canvas
    // and from there to the Avalonia's controls (for example to the control that is shown under the overlay canvas).
    const style = canvas.style;
    style.position = "fixed";
    style.pointerEvents = "none";
    style.margin = "0";
    style.padding = "0";
    style.border = "0";
    style.outline = "none";
    style.touchAction = "none";
    style.zIndex = "1";

    // The element is added directly to the body and not to the Avalonia's container. This is required because Avalonia subscribes the pointer events on its container
    // and when the pointer events of the overlay canvas would bubble to that container, then Avalonia would also process them (for example it would capture the pointer).
    // With z-index the canvas is above any Avalonia's content.
    globalThis.document.body.appendChild(canvas);

    const info = { canvas: canvas, left: left, top: top, width: Math.max(1, width), height: Math.max(1, height), isVisible: true, opacity: 1, clipLeft: 0, clipTop: 0, clipRight: width, clipBottom: height };
    overlayCanvases.set(canvasId, info);

    applyOverlayCanvasBounds(info);

    if (!isOverlayWindowEventsSubscribed) {
        // The position of the Avalonia's canvas can change when the browser window is resized or scrolled
        window.addEventListener("resize", updateAllOverlayCanvases);
        window.addEventListener("scroll", updateAllOverlayCanvases, true);
        isOverlayWindowEventsSubscribed = true;
    }

    return true;
}

// Updates the position, size, visibility and opacity of the overlay canvas that was created by createOverlayCanvas.
// The bounds are in css pixels and are relative to the top-left corner of the Avalonia's canvas.
// The clip values define the visible rectangle inside the canvas (relative to the top-left corner of the overlay canvas) - this is used to clip the canvas by the parent controls.
// The size of the canvas back buffer is automatically updated by the resize observer (see onResize).
export function setOverlayCanvasBounds(canvasId, left, top, width, height, isVisible, opacity, clipLeft, clipTop, clipRight, clipBottom) {
    const info = overlayCanvases.get(canvasId);

    if (!info)
        return false;

    info.left = left;
    info.top = top;
    info.width = width;
    info.height = height;
    info.isVisible = isVisible;
    info.opacity = opacity;
    info.clipLeft = clipLeft;
    info.clipTop = clipTop;
    info.clipRight = clipRight;
    info.clipBottom = clipBottom;

    applyOverlayCanvasBounds(info);
    return true;
}

// Removes the overlay canvas from the DOM
export function removeOverlayCanvas(canvasId) {
    log("removeOverlayCanvas canvasId:" + canvasId);

    const info = overlayCanvases.get(canvasId);

    if (!info)
        return;

    overlayCanvases.delete(canvasId);

    if (initialCanvas === info.canvas)
        initialCanvas = null;

    if (resizeObserver)
        resizeObserver.unobserve(info.canvas);

    if (canvasToDisplaySizeMap)
        canvasToDisplaySizeMap.delete(info.canvas);

    info.canvas.remove();

    if (overlayCanvases.size === 0 && isOverlayWindowEventsSubscribed) {
        window.removeEventListener("resize", updateAllOverlayCanvases);
        window.removeEventListener("scroll", updateAllOverlayCanvases, true);
        isOverlayWindowEventsSubscribed = false;
    }
}

function getAvaloniaCanvas() {
    return globalThis.document.querySelector("canvas.avalonia-canvas");
}

function updateAllOverlayCanvases() {
    overlayCanvases.forEach(info => applyOverlayCanvasBounds(info));
}

function applyOverlayCanvasBounds(info) {
    const avaloniaCanvas = getAvaloniaCanvas();
    const origin = avaloniaCanvas ? avaloniaCanvas.getBoundingClientRect() : { left: 0, top: 0 };

    const style = info.canvas.style;

    const isVisible = info.isVisible && info.width > 0 && info.height > 0 && info.clipRight > info.clipLeft && info.clipBottom > info.clipTop;

    if (!isVisible) {
        // visibility: hidden is used instead of display: none because with display: none the size of the canvas would become 0.
        // This would reallocate the WebGL back buffers (clearing the rendered image) and when the canvas is shown again
        // the SceneView would not render a new frame (it does not know that the content was cleared because the final size is the same).
        // With visibility: hidden the canvas keeps its size and content.
        style.visibility = "hidden";
        return;
    }

    style.left = (origin.left + info.left) + "px";
    style.top = (origin.top + info.top) + "px";
    style.width = info.width + "px";
    style.height = info.height + "px";
    style.opacity = info.opacity < 1 ? String(info.opacity) : "";

    // clip-path: inset(top right bottom left) - the values are distances from the edges of the canvas
    const insetTop = Math.max(0, info.clipTop);
    const insetLeft = Math.max(0, info.clipLeft);
    const insetRight = Math.max(0, info.width - info.clipRight);
    const insetBottom = Math.max(0, info.height - info.clipBottom);

    style.clipPath = (insetTop > 0 || insetLeft > 0 || insetRight > 0 || insetBottom > 0)
        ? `inset(${insetTop}px ${insetRight}px ${insetBottom}px ${insetLeft}px)`
        : "";

    style.display = "block";
    style.visibility = "visible";
}

export function setPointerCapture(canvasId, pointerId) {
    log("setPointerCapture canvasId:" + canvasId);

    const canvas = getCanvas(canvasId);

    if (canvas) {
        try {
            canvas.setPointerCapture(pointerId);
        }
        catch (ex) {
            // prevent an error when pointerId event was already finished and does not exist anymore when this is called
        } 
    }
}

export function releasePointerCapture(canvasId, pointerId) {
    log("releasePointerCapture canvasId:" + canvasId);

    const canvas = getCanvas(canvasId);

    if (canvas) {
        try {
            canvas.releasePointerCapture(pointerId);
        }
        catch (ex) {
            // prevent an error when pointerId event was already finished and does not exist anymore when this is called
        } 
    }
}

export function disconnectWebGLCanvas(canvasId) {
    log("disconnectWebGLCanvas canvasId:" + canvasId);

    unsubscribeBrowserEvents(canvasId, true, true);

    const canvas = getCanvas(canvasId);

    if (canvas) {
        if (initialCanvas === canvas)
            initialCanvas = null;

        if (offscreenCanvases.get(canvasId) === canvas) {
            offscreenCanvases.delete(canvasId); // OffscreenCanvas is not observed by the resizeObserver
        }
        else {
            if (resizeObserver)
                resizeObserver.unobserve(canvas);

            if (canvasToDisplaySizeMap)
                canvasToDisplaySizeMap.delete(canvas);
        }

        const dotnet = globalThis.getDotnetRuntime(0);
        if (dotnet && dotnet.Module["canvas"] === canvas)
            dotnet.Module["canvas"] = null;
    }
}

export function showRawBitmap(canvasId, width, height, pixelData, displayStyle) {
    log("showRawBitmap canvasId:" + canvasId);

    const canvas = document.getElementById(canvasId);

    if (canvas) {
        const dpi = window.devicePixelRatio || 1.0;

        // CSS size
        canvas.style.width = width / dpi + "px";
        canvas.style.height = height / dpi + "px";

        // Backing buffer size (actual pixel buffer)
        canvas.width = width;
        canvas.height = height;

        if (displayStyle)
            canvas.style.display = displayStyle;

        const ctx = canvas.getContext("2d");

        // Create ImageData from your array
        const byteArray = new Uint8ClampedArray(pixelData.buffer);
        const img = new ImageData(byteArray, width, height);

        // Draw it
        ctx.putImageData(img, 0, 0);
    }
}


function onFrameUpdate()
{
    if (!interop || !isUpdating)
        return;

    interop.OnFrameUpdateJsCallback();

    requestAnimationFrame(onFrameUpdate);
}

// From https://webglfundamentals.org/webgl/lessons/webgl-resizing-the-canvas.html
function onResize(entries) {
    for (const entry of entries) {
        const canvas = entry.target;
        if (!canvasToDisplaySizeMap.has(canvas)) // if canvas is not in the canvasToDisplaySizeMap, then it may be already diconnected
            continue;

        let width;
        let height;
        let dpr = window.devicePixelRatio;
        if (entry.devicePixelContentBoxSize) {
            // NOTE: Only this path gives the correct answer
            // The other 2 paths are an imperfect fallback
            // for browsers that don't provide anyway to do this
            width = entry.devicePixelContentBoxSize[0].inlineSize;
            height = entry.devicePixelContentBoxSize[0].blockSize;
            dpr = 1; // it's already in width and height
        } else if (entry.contentBoxSize) {
            if (entry.contentBoxSize[0]) {
                width = entry.contentBoxSize[0].inlineSize;
                height = entry.contentBoxSize[0].blockSize;
            } else {
                // legacy
                width = entry.contentBoxSize.inlineSize;
                height = entry.contentBoxSize.blockSize;
            }
        } else {
            // legacy
            width = entry.contentRect.width;
            height = entry.contentRect.height;
        }

        
        const displayWidth = Math.round(width * dpr);
        const displayHeight = Math.round(height * dpr);

        const [oldWidth, oldHeight] = canvasToDisplaySizeMap.get(canvas);

        if (displayWidth !== oldWidth || displayHeight !== oldHeight) {
            canvasToDisplaySizeMap.set(canvas, [displayWidth, displayHeight]);

            // Make the size of canvas back buffers the correct size
            canvas.width = displayWidth;
            canvas.height = displayHeight;

            if (interop)
                interop.OnCanvasResizedJsCallback(canvas.id, displayWidth, displayHeight, window.devicePixelRatio); // report size change to render the next frame
        }
    }
}

function subscribeBrowserEventsInt(canvas, subscribeMouseEvents, subscribeRequestAnimationFrame, preventShowingContextMenu) {
    if (subscribeMouseEvents && canvas) {
        canvas.addEventListener("pointermove", pointerMove, false);
        canvas.addEventListener("pointerdown", pointerDown, false);
        canvas.addEventListener("pointerup", pointerUp, false);
        canvas.addEventListener("pointerenter", pointerEnter, false);
        canvas.addEventListener("pointerleave", pointerLeave, false);
        canvas.addEventListener("touchstart", touchStart, false);
        canvas.addEventListener("touchmove", touchMove, false);
        canvas.addEventListener("touchend", touchEnd, false);
        canvas.addEventListener("wheel", mouseWheel, false);

        if (preventShowingContextMenu)
            canvas.addEventListener("contextmenu", function (e) { e.preventDefault(); }, false);

        log("mouse events subscribed");
    }

    if (subscribeRequestAnimationFrame && !isUpdating) {
        isUpdating = true;
        requestAnimationFrame(onFrameUpdate);
    }
}

function getCanvas(canvasId) {
    const offscreenCanvas = offscreenCanvases.get(canvasId);
    if (offscreenCanvas)
        return offscreenCanvas;

    if (initialCanvas && (!canvasId || initialCanvas.id === canvasId))
        return initialCanvas;

    const canvas = globalThis.document.getElementById(canvasId);

    if (!canvas)
        logError("Canvas not found: " + canvasId);

    return canvas;
}

function getKeyboardModifiers(e) {
    return (e.shiftKey ? 4 : 0) + (e.ctrlKey ? 2 : 0) + (e.altKey ? 1 : 0); // See Ab4d.SharpEngine.Common.KeyboardModifiers
}

function log(message) {
    if (isLogging)
        console.log("sharp-engine.js: " + message);
}

function logWarn(message) {
    console.warn("sharp-engine.js: " + message);
}

function logError(message) {
    console.error("sharp-engine.js: " + message);
}

function checkPinch(e, callPinchZoom) {
    var isPinchZoomStarted = false;

    if (e.touches.length === 2) {
        if (!isPinchZooming) {
            isPinchZooming = true;
            isPinchZoomStarted = true;
        }
    }
    else {
        if (isPinchZooming) {
            isPinchZooming = false;
            interop.OnPinchZoomEndedJsCallback(e.currentTarget.id);
        }
    }

    if (isPinchZooming) {
        var pinchDistance = Math.hypot(e.touches[0].pageX - e.touches[1].pageX, e.touches[0].pageY - e.touches[1].pageY);

        if (pinchDistance > 0) {
            var centerX = (e.touches[0].clientX + e.touches[1].clientX) * 0.5;
            var centerY = (e.touches[0].clientY + e.touches[1].clientY) * 0.5;

            const rect = e.touches[0].target.getBoundingClientRect();
            centerX -= rect.left;
            centerY -= rect.top;

            if (isPinchZoomStarted)
                interop.OnPinchZoomStartedJsCallback(e.currentTarget.id, pinchDistance, centerX, centerY);
            else if (callPinchZoom)
                interop.OnPinchZoomJsCallback(e.currentTarget.id, pinchDistance, centerX, centerY);
        }
    }
}


const pointerMove = (e) => {
    if (!interop)
        return;

    e.preventDefault();

    if (isPinchZooming)
        return;

    interop.OnPointerMovedJsCallback(e.currentTarget.id, e.offsetX, e.offsetY, e.buttons, getKeyboardModifiers(e));
}

const pointerDown = (e) => {
    if (!interop)
        return;

    e.preventDefault();

    if (isPinchZooming)
        return;

    interop.OnPointerDownJsCallback(e.currentTarget.id, e.offsetX, e.offsetY, e.button, e.buttons, e.pointerId, getKeyboardModifiers(e));
}

const pointerUp = (e) => {
    if (!interop)
        return;

    e.preventDefault();

    if (isPinchZooming)
        return;

    interop.OnPointerUpJsCallback(e.currentTarget.id, e.offsetX, e.offsetY, e.button, e.buttons, e.pointerId, getKeyboardModifiers(e));
}

const pointerEnter = (e) => {
    if (!interop)
        return;

    e.preventDefault();

    if (isPinchZooming)
        return;

    interop.OnPointerEnterJsCallback(e.currentTarget.id, e.offsetX, e.offsetY, e.buttons, getKeyboardModifiers(e));
}

const pointerLeave = (e) => {
    if (!interop)
        return;

    e.preventDefault();

    if (isPinchZooming)
        return;

    interop.OnPointerLeaveJsCallback(e.currentTarget.id, e.offsetX, e.offsetY, e.buttons, getKeyboardModifiers(e));
}

const mouseWheel = (e) => {
    if (!interop)
        return;

    e.preventDefault();

    interop.OnMouseWheelJsCallback(e.currentTarget.id, e.deltaX, e.deltaY, e.offsetX, e.offsetY, e.buttons, getKeyboardModifiers(e));
}

const touchStart = (e) => {
    if (!interop)
        return;

    e.preventDefault();

    if (e.touches.length === 1) {
        var button = 0;
        var touch = e.changedTouches[0];
        var bcr = e.target.getBoundingClientRect();
        var x = touch.clientX - bcr.x;
        var y = touch.clientY - bcr.y;
        var keyboardModifiers = getKeyboardModifiers(e);

        interop.OnPointerMovedJsCallback(e.currentTarget.id, x, y, e.buttons, keyboardModifiers);
        interop.OnPointerDownJsCallback(e.currentTarget.id, button, keyboardModifiers);
    }

    checkPinch(e, false);
}

const touchMove = (e) => {
    if (!interop)
        return;

    e.preventDefault();

    checkPinch(e, true);

     if (e.touches.length === 1) {
        var touch = e.changedTouches[0];
        var bcr = e.target.getBoundingClientRect();
        var x = touch.clientX - bcr.x;
        var y = touch.clientY - bcr.y;

        interop.OnPointerMovedJsCallback(e.currentTarget.id, x, y, 1, getKeyboardModifiers(e));
    }
}

const touchEnd = (e) => {
    if (!interop)
        return;

    e.preventDefault();

    if (e.touches.length === 0) {
        var button = 0;
        var touch = e.changedTouches[0];
        var bcr = e.target.getBoundingClientRect();
        var x = touch.clientX - bcr.x;
        var y = touch.clientY - bcr.y;
        var keyboardModifiers = getKeyboardModifiers(e);

        interop.OnPointerMovedJsCallback(e.currentTarget.id, x, y, e.buttons, keyboardModifiers);
        interop.OnPointerUpJsCallback(e.currentTarget.id, button, keyboardModifiers);
    }
    
    checkPinch(e, false);
}
