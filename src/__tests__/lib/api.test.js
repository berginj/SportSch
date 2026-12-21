import { describe, it, expect, beforeEach, vi } from 'vitest';
import { apiFetch, apiBase } from '../../lib/api';
import { LEAGUE_HEADER_NAME, LEAGUE_STORAGE_KEY } from '../../lib/constants';

describe('api', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    localStorage.clear();
    global.fetch.mockClear();
  });

  describe('apiBase', () => {
    it('should return empty string in production', () => {
      vi.stubEnv('DEV', false);
      expect(apiBase()).toBe('');
      vi.unstubAllEnvs();
    });

    it('should return API base URL in development', () => {
      vi.stubEnv('DEV', true);
      vi.stubEnv('VITE_API_BASE_URL', 'http://localhost:7071');
      expect(apiBase()).toBe('http://localhost:7071');
      vi.unstubAllEnvs();
    });

    it('should trim trailing slashes', () => {
      vi.stubEnv('DEV', true);
      vi.stubEnv('VITE_API_BASE_URL', 'http://localhost:7071///');
      expect(apiBase()).toBe('http://localhost:7071');
      vi.unstubAllEnvs();
    });
  });

  describe('apiFetch', () => {
    it('does not display raw Azure HTML on signed-out 401 responses', async () => {
      global.fetch.mockResolvedValue({ ok: false, status: 401, text: async () => '<!DOCTYPE html><html><body><h1>401 Unauthorized</h1></body></html>' });
      await expect(apiFetch('/api/me')).rejects.toMatchObject({ status: 401, message: 'Please sign in to continue.' });
      global.fetch.mockResolvedValue({ ok: false, status: 401, text: async () => '401 Unauthorized' });
      await expect(apiFetch('/api/me')).rejects.toMatchObject({ status: 401, message: 'Please sign in to continue.' });
    });
    it('discards a response after the selected league changes', async () => {
      let league = 'league-a';
      localStorage.getItem.mockImplementation(() => league);
      let finish;
      global.fetch.mockImplementation(() => new Promise((resolve) => { finish = resolve; }));
      const pending = apiFetch('/api/slots', { leagueId: 'league-a' });
      league = 'league-b';
      finish({ ok: true, text: async () => JSON.stringify({ data: ['old-game'] }) });
      await expect(pending).rejects.toMatchObject({ name: 'AbortError' });
    });

    it('does not start an old workflow follow-up request in the new league', async () => {
      localStorage.getItem.mockReturnValue('league-b');
      await expect(apiFetch('/api/slots', { leagueId: 'league-a' })).rejects.toMatchObject({ name: 'AbortError' });
      expect(global.fetch).not.toHaveBeenCalled();
    });

    it('does not scope or discard global session and access-discovery requests', async () => {
      let league = 'league-a';
      localStorage.getItem.mockImplementation(() => league);
      let finish;
      global.fetch.mockImplementation(() => new Promise((resolve) => { finish = resolve; }));
      const pending = apiFetch('/api/accessrequests/mine');
      expect(global.fetch.mock.calls[0][1].headers.has(LEAGUE_HEADER_NAME)).toBe(false);
      league = 'league-b';
      finish({ ok: true, text: async () => JSON.stringify({ data: [] }) });
      await expect(pending).resolves.toEqual([]);
    });

    it('should attach x-league-id header from localStorage', async () => {
      localStorage.getItem.mockReturnValue('test-league-123');

      global.fetch.mockResolvedValue({
        ok: true,
        text: () => Promise.resolve(JSON.stringify({ data: { success: true } })),
      });

      const result = await apiFetch('/api/slots');

      expect(result).toEqual({ success: true });
      expect(global.fetch).toHaveBeenCalledWith(
        '/api/slots',
        expect.objectContaining({
          headers: expect.any(Headers),
          credentials: 'include',
        })
      );
      expect(localStorage.getItem).toHaveBeenCalledWith(LEAGUE_STORAGE_KEY);
    });

    it('should set Content-Type header for JSON body', async () => {
      global.fetch.mockResolvedValue({
        ok: true,
        text: () => Promise.resolve(JSON.stringify({ data: { success: true } })),
      });

      await apiFetch('/api/slots', {
        method: 'POST',
        body: JSON.stringify({ gameDate: '2026-01-16' }),
      });

      const callArgs = global.fetch.mock.calls[0];
      const headers = callArgs[1].headers;
      expect(headers.get('Content-Type')).toBe('application/json');
    });

    it('should not set Content-Type header for FormData', async () => {
      global.fetch.mockResolvedValue({
        ok: true,
        text: () => Promise.resolve(JSON.stringify({ data: { success: true } })),
      });

      const formData = new FormData();
      formData.append('file', 'test');

      await apiFetch('/api/upload', {
        method: 'POST',
        body: formData,
      });

      const callArgs = global.fetch.mock.calls[0];
      const headers = callArgs[1].headers;
      expect(headers.has('Content-Type')).toBe(false);
    });

    it('should unwrap data envelope', async () => {
      global.fetch.mockResolvedValue({
        ok: true,
        text: () => Promise.resolve(JSON.stringify({ data: { id: '123', name: 'Test' } })),
      });

      const result = await apiFetch('/api/slots');

      expect(result).toEqual({ id: '123', name: 'Test' });
    });

    it('should return raw data if no envelope', async () => {
      global.fetch.mockResolvedValue({
        ok: true,
        text: () => Promise.resolve(JSON.stringify({ id: '123', name: 'Test' })),
      });

      const result = await apiFetch('/api/slots');

      expect(result).toEqual({ id: '123', name: 'Test' });
    });

    it('should handle error responses with error codes', async () => {
      global.fetch.mockResolvedValue({
        ok: false,
        status: 404,
        text: () => Promise.resolve(JSON.stringify({
          error: {
            code: 'FIELD_NOT_FOUND',
            message: 'Field not found'
          }
        })),
      });

      await expect(apiFetch('/api/fields/invalid')).rejects.toThrow();
    });

    it('broadcasts session expiry for authenticated 401 responses', async () => {
      const dispatchSpy = vi.spyOn(window, 'dispatchEvent');
      global.fetch.mockResolvedValue({
        ok: false,
        status: 401,
        text: () => Promise.resolve(JSON.stringify({
          error: { code: 'UNAUTHENTICATED', message: 'Please sign in to continue.' },
        })),
      });

      await expect(apiFetch('/api/slots')).rejects.toMatchObject({ status: 401 });
      expect(dispatchSpy).toHaveBeenCalledWith(expect.objectContaining({
        type: 'gameswap:session-expired',
      }));
      dispatchSpy.mockRestore();
    });

    it('should handle error responses without error codes', async () => {
      global.fetch.mockResolvedValue({
        ok: false,
        status: 500,
        text: () => Promise.resolve(JSON.stringify({
          error: 'Internal Server Error'
        })),
      });

      await expect(apiFetch('/api/slots')).rejects.toThrow('Internal Server Error');
    });

    it('should handle network errors', async () => {
      global.fetch.mockRejectedValue(new Error('Network error'));

      await expect(apiFetch('/api/slots')).rejects.toThrow('Network error');
    });

    it('should handle non-JSON responses', async () => {
      global.fetch.mockResolvedValue({
        ok: true,
        text: () => Promise.resolve('plain text response'),
      });

      const result = await apiFetch('/api/export');

      expect(result).toBe('plain text response');
    });

    it('should handle empty responses', async () => {
      global.fetch.mockResolvedValue({
        ok: true,
        text: () => Promise.resolve(''),
      });

      const result = await apiFetch('/api/slots');

      expect(result).toBe(null);
    });

    it('should preserve custom headers', async () => {
      global.fetch.mockResolvedValue({
        ok: true,
        text: () => Promise.resolve(JSON.stringify({ data: {} })),
      });

      await apiFetch('/api/slots', {
        headers: {
          'X-Custom-Header': 'custom-value',
        },
      });

      const callArgs = global.fetch.mock.calls[0];
      const headers = callArgs[1].headers;
      expect(headers.get('X-Custom-Header')).toBe('custom-value');
    });

    it('should include credentials', async () => {
      global.fetch.mockResolvedValue({
        ok: true,
        text: () => Promise.resolve(JSON.stringify({ data: {} })),
      });

      await apiFetch('/api/slots');

      const callArgs = global.fetch.mock.calls[0];
      expect(callArgs[1].credentials).toBe('include');
    });

    it('should attach error details to thrown error', async () => {
      global.fetch.mockResolvedValue({
        ok: false,
        status: 409,
        headers: new Headers({
          'x-ms-middleware-request-id': 'middleware-123',
        }),
        text: () => Promise.resolve(JSON.stringify({
          error: {
            code: 'SLOT_CONFLICT',
            message: 'Slot conflicts with existing slot',
            details: { conflictingSlotId: 'slot-123', requestId: 'req-123' }
          }
        })),
      });

      try {
        await apiFetch('/api/slots');
      } catch (error) {
        expect(error.status).toBe(409);
        expect(error.code).toBe('SLOT_CONFLICT');
        expect(error.details).toEqual({ conflictingSlotId: 'slot-123', requestId: 'req-123' });
        expect(error.requestId).toBe('req-123');
        expect(error.middlewareRequestId).toBe('middleware-123');
      }
    });

    it('should preserve raw non-json error responses for troubleshooting', async () => {
      global.fetch.mockResolvedValue({
        ok: false,
        status: 500,
        headers: new Headers(),
        text: () => Promise.resolve('upstream proxy error'),
      });

      try {
        await apiFetch('/api/field-inventory/preview');
      } catch (error) {
        expect(error.status).toBe(500);
        expect(error.responseText).toBe('upstream proxy error');
      }
    });
  });
});
