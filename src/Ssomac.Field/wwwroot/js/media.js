import * as db from './offline-db.js';

const STORE = 'adjuntos';

// ---------- Fotos ----------

async function comprimir(file, maxLado = 1280, calidad = 0.8) {
    const bmp = await createImageBitmap(file, { imageOrientation: 'from-image' });
    const escala = Math.min(1, maxLado / Math.max(bmp.width, bmp.height));
    const w = Math.round(bmp.width * escala);
    const h = Math.round(bmp.height * escala);
    const canvas = document.createElement('canvas');
    canvas.width = w;
    canvas.height = h;
    canvas.getContext('2d').drawImage(bmp, 0, 0, w, h);
    bmp.close();
    const blob = await new Promise(r => canvas.toBlob(r, 'image/jpeg', calidad));
    if (!blob) throw new Error('No se pudo comprimir la imagen.');
    return blob;
}

function registro(id, registroId, campoRef, tipo, contentType, blob) {
    return {
        id, registroId, campoRef, tipo, contentType,
        tamano: blob.size, subido: false, creadoUtc: new Date().toISOString(), blob
    };
}

export async function guardarFoto(inputId, id, registroId, campoRef) {
    const input = document.getElementById(inputId);
    const file = input?.files?.[0];
    if (!file) return false;
    try {
        const blob = await comprimir(file);
        await db.put(STORE, registro(id, registroId, campoRef, 'Foto', 'image/jpeg', blob));
        return true;
    } finally {
        input.value = '';   // permite elegir la misma foto otra vez
    }
}

// ---------- Firma ----------

const pads = new Map();

export function iniciarFirma(canvasId) {
    const c = document.getElementById(canvasId);
    if (!c) return;
    const dpr = window.devicePixelRatio || 1;
    c.width = Math.round(c.clientWidth * dpr);
    c.height = Math.round(c.clientHeight * dpr);
    const ctx = c.getContext('2d');
    ctx.scale(dpr, dpr);
    ctx.lineWidth = 2.5;
    ctx.lineCap = 'round';
    ctx.lineJoin = 'round';
    ctx.strokeStyle = '#111';

    const est = { dibujando: false, puntos: 0 };
    const pos = e => {
        const r = c.getBoundingClientRect();
        return { x: e.clientX - r.left, y: e.clientY - r.top };
    };

    c.onpointerdown = e => {
        c.setPointerCapture(e.pointerId);
        est.dibujando = true;
        const p = pos(e);
        ctx.beginPath();
        ctx.moveTo(p.x, p.y);
        e.preventDefault();
    };
    c.onpointermove = e => {
        if (!est.dibujando) return;
        const p = pos(e);
        ctx.lineTo(p.x, p.y);
        ctx.stroke();
        est.puntos++;
    };
    c.onpointerup = c.onpointercancel = () => { est.dibujando = false; };

    pads.set(canvasId, est);
}

export function limpiarFirma(canvasId) {
    const c = document.getElementById(canvasId);
    if (!c) return;
    const ctx = c.getContext('2d');
    ctx.save();
    ctx.setTransform(1, 0, 0, 1, 0, 0);
    ctx.clearRect(0, 0, c.width, c.height);
    ctx.restore();
    const est = pads.get(canvasId);
    if (est) est.puntos = 0;
}

// Un toque suelto no cuenta como firma
export const firmaVacia = canvasId => (pads.get(canvasId)?.puntos ?? 0) < 10;

export async function guardarFirma(canvasId, id, registroId, campoRef) {
    const c = document.getElementById(canvasId);
    // Se exporta sobre fondo blanco: el trazo es negro y se vería mal sobre fondo transparente
    const t = document.createElement('canvas');
    t.width = c.width;
    t.height = c.height;
    const tctx = t.getContext('2d');
    tctx.fillStyle = '#fff';
    tctx.fillRect(0, 0, t.width, t.height);
    tctx.drawImage(c, 0, 0);
    const blob = await new Promise(r => t.toBlob(r, 'image/png'));
    await db.put(STORE, registro(id, registroId, campoRef, 'Firma', 'image/png', blob));
    pads.delete(canvasId);
}

// ---------- Lectura y mantenimiento ----------

export async function urlObjeto(id) {
    const r = await db.get(STORE, id);
    return r?.blob ? URL.createObjectURL(r.blob) : null;
}

export const liberarUrl = url => URL.revokeObjectURL(url);

// Solo metadatos: los blobs no cruzan a .NET
export async function listarAdjuntos(registroId) {
    const todos = await db.getAllByIndex(STORE, 'registroId', registroId);
    return todos.map(({ blob, ...meta }) => meta);
}

export async function leerBytes(id) {
    const r = await db.get(STORE, id);
    return r?.blob ? new Uint8Array(await r.blob.arrayBuffer()) : null;
}

export async function marcarSubido(id) {
    const r = await db.get(STORE, id);
    if (!r) return;
    r.subido = true;
    await db.put(STORE, r);
}

export const eliminar = ids => db.removeMany(STORE, ids);

export async function eliminarDeRegistro(registroId) {
    const todos = await db.getAllByIndex(STORE, 'registroId', registroId);
    await db.removeMany(STORE, todos.map(a => a.id));
}

// Archivo que ya está en el servidor: se marca como subido para no volver a enviarlo
export async function guardarDescargado(id, registroId, campoRef, tipo, contentType, bytes) {
    const blob = new Blob([bytes], { type: contentType });
    await db.put(STORE, {
        id, registroId, campoRef, tipo, contentType,
        tamano: blob.size, subido: true, creadoUtc: new Date().toISOString(), blob
    });
}

// Solo metadatos de todos los archivos del equipo
export async function listarTodosMeta() {
    const todos = await db.getAll(STORE);
    return todos.map(({ blob, ...meta }) => meta);
}

// [usado, cuota] en bytes
export async function espacio() {
    if (!navigator.storage?.estimate) return null;
    const e = await navigator.storage.estimate();
    return [e.usage ?? 0, e.quota ?? 0];
}