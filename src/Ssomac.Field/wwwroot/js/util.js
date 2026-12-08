export function fechaHoy() {
    const d = new Date();
    const p = n => String(n).padStart(2, '0');
    return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}`;
}

export function formatear(iso) {
    return new Date(iso).toLocaleString('es-PE', { dateStyle: 'short', timeStyle: 'short' });
}

export function horaAhora() {
    const d = new Date();
    const p = n => String(n).padStart(2, '0');
    return `${p(d.getHours())}:${p(d.getMinutes())}`;
}

// Posición de un toque dentro de un elemento, como fracción 0..1
export function fraccion(id, clientX, clientY) {
    const r = document.getElementById(id).getBoundingClientRect();
    return [(clientX - r.left) / r.width, (clientY - r.top) / r.height];
}