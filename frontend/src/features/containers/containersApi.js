import { apiGet } from '../../lib/api';

export const getContainerList = (subId, params) =>
  apiGet(`/api/cusdec/${subId}/containers?${params}`);

export const getContainerDetail = (subId, containerId) =>
  apiGet(`/api/cusdec/${subId}/containers/${containerId}`);

export const getContainerHistory = (subId, containerId) =>
  apiGet(`/api/cusdec/${subId}/containers/${containerId}/status`);
