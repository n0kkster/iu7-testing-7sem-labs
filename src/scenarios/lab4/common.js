import http from 'k6/http';
import { check, sleep } from 'k6';

const context = JSON.parse(open(__ENV.LAB4_CONTEXT || '../../results/load_context.json'));

export const apiUrl = context.apiUrl;

export function getRandomUser() {
    const idx = Math.floor(Math.random() * context.users.length);
    return context.users[idx];
}

export function login(user) {
    const payload = JSON.stringify({
        username: user.username,
        password: user.password
    });

    const res = http.post(`${context.apiUrl}/api/v2/users/login`, payload, {
        headers: { 'Content-Type': 'application/json' },
        tags: { name: 'POST /users/login' }
    });

    check(res, {
        'login success (200)': (r) => r.status === 200,
        'has token': (r) => r.json('token') !== undefined
    });

    return res.json('token');
}

export function executeUserJourney(token, errorRate = 0.0) {
    const isErrorIteration = Math.random() < errorRate;

    const headers = {
        'Content-Type': 'application/json',
        'Authorization': isErrorIteration ? 'Bearer INVALID_EXPIRED_TOKEN' : `Bearer ${token}`
    };

    const systemsRes = http.get(`${context.apiUrl}/api/v2/systems?teamId=${context.teamId}`, {
        headers: headers,
        tags: { name: 'GET /systems' }
    });

    if (!isErrorIteration) {
        check(systemsRes, { 'get systems 200': (r) => r.status === 200 });
    }

    sleep(Math.random() * 0.5 + 0.3);

    const targetSystemId = isErrorIteration
        ? '00000000-0000-0000-0000-000000000000'
        : context.systemId;

    const compRes = http.get(`${context.apiUrl}/api/v2/systems/${targetSystemId}/components`, {
        headers: headers,
        tags: { name: 'GET /systems/{id}/components' }
    });

    sleep(Math.random() * 0.3 + 0.2);

    const targetCompId = context.components[Math.floor(Math.random() * context.components.length)];

    const analysisPayload = JSON.stringify({
        type: 'CascadingFailure',
        componentId: isErrorIteration ? '00000000-0000-0000-0000-000000000000' : targetCompId
    });

    const analysisRes = http.post(`${context.apiUrl}/api/v2/analysis`, analysisPayload, {
        headers: headers,
        tags: { name: 'POST /analysis' }
    });

    if (!isErrorIteration) {
        check(analysisRes, { 'analysis 200': (r) => r.status === 200 });
    }

    sleep(Math.random() * 0.5 + 0.5);
}
