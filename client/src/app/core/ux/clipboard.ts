/**
 * Copies text to the clipboard; where the browser won't (no permission, not a secure origin), downloads it as
 * `filename` instead. Says which it did.
 */
export async function copyOrDownload(text: string, filename: string): Promise<'copied' | 'downloaded'> {
  try {
    await navigator.clipboard.writeText(text);
    return 'copied';
  } catch {
    const url = URL.createObjectURL(new Blob([text], { type: 'application/json' }));
    const a = document.createElement('a');
    a.href = url;
    a.download = filename;
    a.click();
    URL.revokeObjectURL(url);
    return 'downloaded';
  }
}
