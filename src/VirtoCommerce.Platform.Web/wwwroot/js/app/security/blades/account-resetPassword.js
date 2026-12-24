angular.module('platformWebApp')
    .controller('platformWebApp.accountResetPasswordController', ['$q', '$scope', '$translate', 'platformWebApp.accounts',
        'platformWebApp.passwordValidationService', function ($q, $scope, $translate, accounts, passwordValidationService) {
        var blade = $scope.blade;

        function initializeBlade() {
            blade.currentEntity = {
                newPassword: '',
                forcePasswordChange: true
            };

            blade.isLoading = false;
        }

        $scope.validatePasswordAsync = function (value) {
            return passwordValidationService.validateUserPasswordAsync(blade.currentEntityId, value);
        }

        $scope.saveChanges = function () {
            blade.isLoading = true;
            blade.error = undefined;

            // From the sign-in methods blade a support user sets a temporary password by user ID: the user always changes it at the next sign-in
            var request = blade.temporaryPasswordUserId
                ? accounts.setTemporaryPassword({ id: blade.temporaryPasswordUserId }, { newPassword: blade.currentEntity.newPassword }).$promise
                : accounts.resetPassword({ userName: blade.currentEntityId }, {
                    newPassword: blade.currentEntity.newPassword,
                    forcePasswordChangeOnNextSignIn: blade.currentEntity.forcePasswordChange
                }).$promise;

            request.catch(function (error) {
                return error && error.data && error.data.errors ? error.data : { succeeded: false, errors: [error && error.data && error.data.message || error.statusText] };
            }).then(function (data) {
                blade.isLoading = false;

                if (!data.succeeded) {
                    blade.error = data.errors && data.errors.length ?
                        data.errors[0] :
                        $translate.instant('platform.blades.resetpassword.labels.fail');
                }
                else {
                    blade.parentBlade.refresh();

                    if (angular.isFunction(blade.onSuccessPasswordResetCallback)) {
                        blade.onSuccessPasswordResetCallback();
                    }

                    $scope.bladeClose();
                }
            });
        };

        blade.headIcon = 'fas fa-key';

        // actions on load
        initializeBlade();
    }]);
