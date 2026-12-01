(() => {
    const profile = window.__FP_PROFILE__;
    if (!profile) return;

    const defineProp = (obj, prop, value) => {
        try {
            Object.defineProperty(obj, prop, {
                get: () => value,
                configurable: true
            });
        } catch (_) {}
    };

    // Hide automation flag
    defineProp(navigator, 'webdriver', undefined);
    defineProp(navigator, 'platform', profile.Platform || 'Win32');
    defineProp(navigator, 'hardwareConcurrency', profile.HardwareConcurrency || 8);
    defineProp(navigator, 'deviceMemory', profile.DeviceMemory || 8);
    defineProp(navigator, 'maxTouchPoints', profile.MaxTouchPoints || 0);
    defineProp(navigator, 'languages', Object.freeze(profile.Languages || ['en-US', 'en']));
    defineProp(navigator, 'language', (profile.Languages && profile.Languages[0]) || 'en-US');

    // Screen & DPR consistency
    if (window.screen) {
        defineProp(window.screen, 'width', profile.ScreenWidth);
        defineProp(window.screen, 'height', profile.ScreenHeight);
        defineProp(window.screen, 'availWidth', profile.ScreenWidth);
        defineProp(window.screen, 'availHeight', Math.max(400, profile.ScreenHeight - 40));
    }
    defineProp(window, 'devicePixelRatio', profile.DevicePixelRatio || 1);

    // Seeded deterministic PRNG
    const mulberry32 = (a) => () => {
        let t = (a += 0x6D2B79F5);
        t = Math.imul(t ^ (t >>> 15), t | 1);
        t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
        return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
    };

    // WebGL vendor/renderer spoofing
    const patchWebGL = (proto) => {
        if (!proto || !proto.getParameter) return;
        const origGetParam = proto.getParameter;
        proto.getParameter = function (param) {
            if (param === 37445) return profile.WebGlVendor;
            if (param === 37446) return profile.WebGlRenderer;
            return origGetParam.apply(this, arguments);
        };
    };
    if (window.WebGLRenderingContext) patchWebGL(WebGLRenderingContext.prototype);
    if (window.WebGL2RenderingContext) patchWebGL(WebGL2RenderingContext.prototype);

    // Seeded Canvas noise
    if (window.CanvasRenderingContext2D) {
        const origGetImageData = CanvasRenderingContext2D.prototype.getImageData;
        CanvasRenderingContext2D.prototype.getImageData = function (sx, sy, sw, sh) {
            const data = origGetImageData.apply(this, arguments);
            const rng = mulberry32(Math.floor((profile.CanvasNoiseSeed || 0.5) * 1e9) ^ (sw * 31 + sh));
            const step = Math.max(4, Math.floor(data.data.length / 32));
            for (let i = 0; i < data.data.length; i += step) {
                const delta = rng() > 0.5 ? 1 : -1;
                data.data[i] = Math.min(255, Math.max(0, data.data[i] + delta));
            }
            return data;
        };
    }

    // Seeded AudioContext noise
    if (window.AudioBuffer && AudioBuffer.prototype.getChannelData) {
        const origGetChannelData = AudioBuffer.prototype.getChannelData;
        AudioBuffer.prototype.getChannelData = function (channel) {
            const arr = origGetChannelData.apply(this, arguments);
            const rng = mulberry32(Math.floor((profile.AudioNoiseSeed || 0.5) * 1e9) + channel);
            for (let i = 0; i < arr.length; i += 256) {
                arr[i] = arr[i] + (rng() - 0.5) * 1e-6;
            }
            return arr;
        };
    }

    // Seeded Font metric jitter
    if (window.CanvasRenderingContext2D && CanvasRenderingContext2D.prototype.measureText) {
        const origMeasureText = CanvasRenderingContext2D.prototype.measureText;
        CanvasRenderingContext2D.prototype.measureText = function (text) {
            const metrics = origMeasureText.apply(this, arguments);
            const jitter = ((profile.FontNoiseSeed || 0.5) - 0.5) * 0.02;
            const origWidth = metrics.width;
            try {
                Object.defineProperty(metrics, 'width', {
                    get: () => origWidth + jitter,
                    configurable: true
                });
            } catch (_) {}
            return metrics;
        };
    }

    // WebRTC local IP spoofing in ICE candidates
    if (window.RTCPeerConnection && profile.WebRtcLocalIp) {
        const OrigRTC = window.RTCPeerConnection;
        window.RTCPeerConnection = function (...args) {
            const pc = new OrigRTC(...args);
            const origAddEventListener = pc.addEventListener.bind(pc);
            pc.addEventListener = (type, listener, options) => {
                if (type === 'icecandidate' && typeof listener === 'function') {
                    const wrapped = (ev) => {
                        if (ev && ev.candidate && ev.candidate.candidate) {
                            const replaced = ev.candidate.candidate.replace(
                                /\b(10\.\d+\.\d+\.\d+|172\.(1[6-9]|2\d|3[01])\.\d+\.\d+|192\.168\.\d+\.\d+)\b/g,
                                profile.WebRtcLocalIp
                            );
                            const cloned = new RTCIceCandidate({
                                candidate: replaced,
                                sdpMid: ev.candidate.sdpMid,
                                sdpMLineIndex: ev.candidate.sdpMLineIndex
                            });
                            listener(new RTCPeerConnectionIceEvent('icecandidate', { candidate: cloned }));
                            return;
                        }
                        listener(ev);
                    };
                    return origAddEventListener(type, wrapped, options);
                }
                return origAddEventListener(type, listener, options);
            };
            return pc;
        };
        window.RTCPeerConnection.prototype = OrigRTC.prototype;
    }
})();
