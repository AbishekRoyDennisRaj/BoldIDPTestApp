import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { Provider } from 'react-redux';
import { configureStore } from '@reduxjs/toolkit';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import authSlice from '@/store/authSlice';
import * as apiClient from '@/services/apiClient';
import * as catalogApi from '@/features/schema-management/catalog/api/schemaCatalogApi';
import * as envApi from '../environment/environmentVariablesApi';
import { DestinationsPage } from './DestinationsPage';

vi.mock('@syncfusion/ej2-react-dropdowns', async () => (await import('@/test/utils/syncfusionDropDownMock')).dropDownsModule);

/** The server never sends a saved secret back: it sends a blank value and lists the name in savedSecrets. */
const saved = {
  id: 'd9', name: 'Partner SFTP', destinationType: 'SFTP', isEnabled: true, version: 3, savedSecrets: ['secret'],
  configurationJson: JSON.stringify({ host: 'h', port: '22', username: 'u', secret: '', destDir: '/in', authType: 'Password', format: 'JSON' }),
};
const NOTE = 'A value is saved. Leave blank to keep it.';

describe('saved destination secrets', () => {
  let puts: Record<string, unknown>[];

  beforeEach(async () => {
    puts = [];
    vi.stubGlobal('fetch', vi.fn(async (_url: string, init?: RequestInit) => {
      if (init?.method === 'PUT') puts.push(JSON.parse(String(init.body)) as Record<string, unknown>);
      return { ok: true, status: 200, json: async () => (init?.method === 'PUT' ? saved : [saved]) };
    }));
    vi.spyOn(envApi, 'fetchEnvironmentVariables').mockResolvedValue([]);
    vi.spyOn(catalogApi, 'listSchemaPackages').mockResolvedValue({ items: [] } as never);
    render(
      <Provider store={configureStore({ reducer: { auth: authSlice } })}><QueryClientProvider client={new QueryClient()}>
        <MemoryRouter><DestinationsPage /></MemoryRouter>
      </QueryClientProvider></Provider>,
    );
    await userEvent.click(await screen.findByRole('button', { name: 'Edit Partner SFTP' }));
  });

  it('keeps the saved secret when it is not re-entered', async () => {
    expect(screen.getByText(NOTE)).toBeInTheDocument();
    expect(screen.getByLabelText('Password *')).toHaveValue('');
    await userEvent.click(screen.getByRole('button', { name: 'Save' }));
    await waitFor(() => expect(puts).toHaveLength(1));
    expect(JSON.parse(String(puts[0].configurationJson))).toMatchObject({ secret: '' });
  });

  it('tests with the saved secret by naming the destination', async () => {
    const request = vi.spyOn(apiClient, 'requestJson').mockImplementation(async (url: string) => (url.endsWith('/test') ? { result: 'Success', message: 'ok' } : []) as never);
    await userEvent.click(screen.getByRole('button', { name: 'Test Connection' }));
    const testCall = () => request.mock.calls.find(([url]) => url.endsWith('/test'));
    await waitFor(() => expect(testCall()).toBeDefined());
    expect(JSON.parse(String(testCall()?.[1]?.body))).toMatchObject({ destinationId: 'd9' });
  });

  it.each([['SFTP Host / Server *', 'other'], ['SSH Port', '1'], ['SSH Username *', 'x']])('asks for the secret again when %s changes', async (label, text) => {
    await userEvent.type(screen.getByLabelText(label), text);
    expect(screen.queryByText(NOTE)).toBeNull();
    expect(screen.getByText('The address or user name changed. Enter it again.')).toBeInTheDocument();
  });

  it('does not promise the saved secret after the authentication method changes', async () => {
    expect(screen.getByText(NOTE)).toBeInTheDocument();
    await userEvent.selectOptions(screen.getByLabelText('Auth Method'), 'SSH Key');
    expect(screen.getByLabelText('Private key file *')).toBeInTheDocument();
    expect(screen.queryByText(NOTE)).toBeNull();
  });
});
