let estado = null;

function cargarJsQR() {
    if (window.jsQR) return Promise.resolve(window.jsQR);
    return new Promise((ok, fallo) => {
        const s = document.createElement('script');
        s.src = 'js/lib/jsQR.js';
        s.onload = () => ok(window.jsQR);
        s.onerror = () => fallo(new Error('Falta wwwroot/js/lib/jsQR.js y este navegador no trae lector de QR.'));
        document.head.appendChild(s);
    });
}

function mensajeError(e) {
    switch (e?.name) {
        case 'NotAllowedError': return 'Permiso de cámara denegado. Actívalo en la configuración del navegador para este sitio.';
        case 'NotFoundError': return 'No se encontró una cámara en este equipo.';
        case 'NotReadableError': return 'La cámara está siendo usada por otra aplicación.';
        default: return e?.message ?? 'No se pudo abrir la cámara.';
    }
}

export async function iniciar(videoId, dotnetRef) {
    await detener();

    const video = document.getElementById(videoId);
    if (!video) throw new Error('No se pudo iniciar el escáner.');
    if (!navigator.mediaDevices?.getUserMedia) throw new Error('La cámara requiere una conexión segura (HTTPS).');

    let stream;
    try {
        stream = await navigator.mediaDevices.getUserMedia({
            video: { facingMode: { ideal: 'environment' }, width: { ideal: 1280 }, height: { ideal: 720 } },
            audio: false
        });
    } catch (e) {
        throw new Error(mensajeError(e));
    }

    video.srcObject = stream;
    video.setAttribute('playsinline', 'true');
    await video.play();

    let detector = null;
    if ('BarcodeDetector' in window) {
        try {
            const formatos = await BarcodeDetector.getSupportedFormats();
            if (formatos.includes('qr_code')) detector = new BarcodeDetector({ formats: ['qr_code'] });
        } catch { detector = null; }
    }

    let jsqr = null;
    if (!detector) {
        try { jsqr = await cargarJsQR(); }
        catch (e) { stream.getTracks().forEach(t => t.stop()); throw e; }
    }

    const canvas = document.createElement('canvas');
    const ctx = canvas.getContext('2d', { willReadFrequently: true });
    const est = { stream, activo: true, ultimo: '', ultimoMs: 0, timer: null };
    estado = est;

    const leer = async () => {
        if (!est.activo) return;
        try {
            if (video.readyState >= 2 && video.videoWidth > 0) {
                let valor = null;
                if (detector) {
                    const r = await detector.detect(video);
                    valor = r[0]?.rawValue ?? null;
                } else {
                    const escala = Math.min(1, 640 / video.videoWidth);
                    canvas.width = Math.round(video.videoWidth * escala);
                    canvas.height = Math.round(video.videoHeight * escala);
                    ctx.drawImage(video, 0, 0, canvas.width, canvas.height);
                    const img = ctx.getImageData(0, 0, canvas.width, canvas.height);
                    valor = jsqr(img.data, canvas.width, canvas.height, { inversionAttempts: 'dontInvert' })?.data ?? null;
                }

                if (valor) {
                    // Mientras el mismo código siga a la vista no se repite; si se aparta 2 s, puede leerse otra vez
                    const ahora = Date.now();
                    const nuevo = valor !== est.ultimo || ahora - est.ultimoMs > 2000;
                    est.ultimo = valor;
                    est.ultimoMs = ahora;
                    if (nuevo) {
                        navigator.vibrate?.(80);
                        await dotnetRef.invokeMethodAsync('AlLeer', valor);
                    }
                }
            }
        } catch { /* un cuadro fallido no detiene el escáner */ }
        if (est.activo) est.timer = setTimeout(leer, 250);
    };
    leer();
}

export async function detener() {
    if (!estado) return;
    estado.activo = false;
    clearTimeout(estado.timer);
    estado.stream.getTracks().forEach(t => t.stop());
    estado = null;
}