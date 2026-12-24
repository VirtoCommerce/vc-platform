angular.module('platformWebApp').factory('platformWebApp.accounts', ['$resource', function ($resource) {
    return $resource('api/platform/security/users/:id', { id: '@Id' }, {
        search: { url: 'api/platform/security/users/search', method: 'POST' },
        save: { url: 'api/platform/security/users/create', method: 'POST' },
        changepassword: { url: 'api/platform/security/users/:id/changepassword', method: 'POST' },
        changeCurrentUserPassword: { url: 'api/platform/security/currentuser/changepassword', method: 'POST' },
        resetPassword: { url: 'api/platform/security/users/:userName/resetpassword', method: 'POST' },
        validatePassword: { url: 'api/platform/security/validatepassword', method: 'POST' },
        validateUserPassword: { url: 'api/platform/security/validateuserpassword', method: 'POST' },
        update: { method: 'PUT' },
        locked: { url: 'api/platform/security/users/:id/locked', method: 'GET' },
        unlock: { url: 'api/platform/security/users/:id/unlock', method: 'POST' },
        lock: { url: 'api/platform/security/users/:id/lock', method: 'POST' },
        getUserApiKeys: { url: 'api/platform/security/users/:id/apikeys', method: 'GET', isArray: true },
        // Returns the saved keys; a key's value is in it only when the save created or replaced the key.
        saveUserApiKey: { url: 'api/platform/security/users/apikeys', method: 'POST', isArray: true },
        regenerateUserApiKey: { url: 'api/platform/security/users/apikeys/:keyId/regenerate', method: 'POST' },
        deleteUserApiKey: { url: 'api/platform/security/users/apikeys', method: 'DELETE' },
        verifyEmail: { url: 'api/platform/security/users/:userId/sendVerificationEmail', method: 'POST' },
        passwordChangeEnabled: { url: 'api/platform/security/passwordchangeenabled', method: 'GET' },
        searchSessions: { url: 'api/platform/security/users/:userId/sessions/search', method: 'POST' },
        terminateSession: { url: 'api/platform/security/users/:userId/sessions/:id', method: 'DELETE' },
        terminateAllSessions: { url: 'api/platform/security/users/:userId/sessions', method: 'DELETE' },
        searchSignInLog: { url: 'api/platform/security/sign-in-log/search', method: 'POST' },
        getSignInLogStats: { url: 'api/platform/security/sign-in-log/stats', method: 'POST' },
        // Sign-in methods of a user: which are enabled for the user, and its keys (password, SSO logins, passkeys)
        getSignInMethods: { url: 'api/platform/security/users/:id/sign-in-methods', method: 'GET' },
        updateSignInMethods: { url: 'api/platform/security/users/:id/sign-in-methods', method: 'PUT' },
        removeSignInKey: { url: 'api/platform/security/users/:id/sign-in-methods/:name/keys/:keyId', method: 'DELETE' },
        sendSetPasswordLink: { url: 'api/platform/security/users/:id/password/send-link', method: 'POST' },
        setTemporaryPassword: { url: 'api/platform/security/users/:id/password/temporary', method: 'POST' }
    });
}]);
